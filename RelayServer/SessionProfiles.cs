using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
namespace SandplayRelay;
partial class Program
{
    static readonly HttpClient ProfileHttp = new() { Timeout = TimeSpan.FromSeconds(5) };
    static string EncodeProfile(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static Dictionary<string, string> ProfileMembers(Room room)
    {
        var members = new Dictionary<string, string>();
        if (room.Host != null) members["host"] = room.HostAccount;
        foreach (var client in room.Clients)
            if (room.Accounts.TryGetValue(client, out var id) && room.Tokens.TryGetValue(client, out var token)) members[token] = id;
        return members;
    }

    static HttpRequestMessage CreateProfileRequest(Room room, string requester, Dictionary<string, string> members, bool checkRoom,
        string? recoveryAction = null, string? guest = null)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var list = new List<object>();
        foreach (var member in members) list.Add(new { token = member.Key, id = member.Value });
        string header = EncodeProfile(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
        string body = EncodeProfile(JsonSerializer.SerializeToUtf8Bytes(new
        {
            iss = "sandtray-relay", aud = "sandtray-session-profiles", iat = now, nbf = now, exp = now + 15,
            room = room.Code, room_created_at = room.CreatedAt, requester, members = list, check_room = checkRoom,
            hosted_session_id = recoveryAction == null ? null : room.HostedSessionId,
            recovery_action = recoveryAction, joining_client = guest
        }));
        string signing = header + "." + body;
        string key = Environment.GetEnvironmentVariable("RELAY_TICKET_SIGNING_KEY")!;
        string assertion = signing + "." + EncodeProfile(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.ASCII.GetBytes(signing)));
        var request = new HttpRequestMessage(HttpMethod.Post, ApiOrigin + "/api/auth/session-profiles/");
        request.Headers.Add("X-Relay-Profiles", assertion);
        return request;
    }

    static bool CanJoinScheduledRoom(Room room, Stream stream, string joiningAccount, out string? scheduledSessionId)
    {
        scheduledSessionId = null;
        string reason = "Room availability could not be verified. Please try again.";
        try
        {
            var host = new Dictionary<string, string> { ["host"] = room.HostAccount };
            using var request = CreateProfileRequest(room, room.HostAccount, host, true,
                room.HostedSessionId == null ? null : "check", joiningAccount);
            using var response = ProfileHttp.SendAsync(request).GetAwaiter().GetResult();
            var status = response.StatusCode;
            if (status == HttpStatusCode.NoContent || status == HttpStatusCode.OK)
            {
                if (response.Headers.TryGetValues("X-Sandtray-Appointment", out var values) &&
                    Guid.TryParseExact(values.FirstOrDefault(), "D", out var appointment))
                    scheduledSessionId = appointment.ToString("D");
                return true;
            }
            if (status == HttpStatusCode.Forbidden) reason = "This room code is not available to your client account.";
            if (status == HttpStatusCode.Gone || status == HttpStatusCode.Conflict)
            {
                bool ended = status == HttpStatusCode.Gone;
                reason = ended ? "This live room has closed." : "This live room was interrupted.";
                CloseRoom(room, ended);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
        {
            Console.WriteLine($"[Relay] Unable to verify scheduled room: {ex.GetType().Name}");
        }
        SendPacket(stream, (byte)MsgType.JoinResult, WriteJoinResult(false, reason));
        return false;
    }

    static async Task<HttpStatusCode> ReadScheduledRoomStatus(Room room, string? recoveryAction = null, string? guest = null)
    {
        var host = new Dictionary<string, string> { ["host"] = room.HostAccount };
        using var request = CreateProfileRequest(room, room.HostAccount, host, true,
            recoveryAction ?? (room.HostedSessionId != null ? "check" : null), guest);
        using var response = await ProfileHttp.SendAsync(request);
        return response.StatusCode;
    }

    static HttpStatusCode CheckRecoveryRoom(Room room, string action, string? guest = null)
    {
        try { return ReadScheduledRoomStatus(room, action, guest).GetAwaiter().GetResult(); }
        catch (Exception error) when (error is HttpRequestException || error is TaskCanceledException)
        {
            Console.WriteLine($"[Relay] Room recovery request failed: {error.GetType().Name}");
            return HttpStatusCode.ServiceUnavailable;
        }
    }

    static bool CanAdmitHostedClient(Room room, string account) => room.HostedSessionId == null ||
        CheckRecoveryRoom(room, "admit", account) == HttpStatusCode.NoContent;

    static void CheckRoomDuringHeartbeat(Room room)
    {
        long next = Interlocked.Read(ref room.NextRoomStatusCheck);
        long now = Environment.TickCount64;
        if (now < next || Interlocked.CompareExchange(ref room.NextRoomStatusCheck, now + 15000, next) != next)
            return;
        _ = Task.Run(async () =>
        {
            try
            {
                var status = await ReadScheduledRoomStatus(room);
                if (status == HttpStatusCode.Gone || status == HttpStatusCode.Conflict)
                    CloseRoom(room, status == HttpStatusCode.Gone);
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException) { }
        });
    }

    static void SignalRoomClose(Stream stream, bool ended)
    {
        try { SendPacket(stream, (byte)(ended ? MsgType.ScheduledRoomClosed : MsgType.RoomInterrupted), Array.Empty<byte>()); }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    static void CloseRoom(Room room, bool ended)
    {
        lock (room.Lock)
        {
            if (room.ScheduledRoomClosed) return;
            room.ScheduledRoomClosed = true;
            void ClosePeer(TcpClient? client, Stream? stream)
            {
                try { if (stream != null) SignalRoomClose(stream, ended); }
                finally { client?.Close(); }
            }
            ClosePeer(room.Host, room.HostStream);
            for (int i = 0; i < room.Clients.Count; i++)
                ClosePeer(room.Clients[i], room.ClientStreams[i]);
        }
    }

    static void RequestProfiles(Room room, TcpClient requester, Stream stream, byte[] payload, HttpClient? http = null)
    {
        if (tickets == null || payload.Length != 0) return;
        Dictionary<string, string> members;
        string requesterId;
        lock (room.Lock)
        {
            if (room.Host != requester && !room.Clients.Contains(requester)) return;
            requesterId = requester == room.Host ? room.HostAccount : room.Accounts[requester];
            long now = Environment.TickCount64;
            if (room.ProfilePending.Contains(requester) ||
                (room.ProfileRequests.TryGetValue(requester, out var last) && now - last < 5000)) return;
            room.ProfileRequests[requester] = now;
            room.ProfilePending.Add(requester);
            members = ProfileMembers(room);
        }
        _ = Task.Run(async () =>
        {
            try
            {
                using var request = CreateProfileRequest(room, requesterId, members, false);
                using var response = await (http ?? ProfileHttp).SendAsync(request);
                if (response.StatusCode == HttpStatusCode.Gone || response.StatusCode == HttpStatusCode.Conflict)
                {
                    CloseRoom(room, response.StatusCode == HttpStatusCode.Gone);
                    return;
                }
                if (!response.IsSuccessStatusCode) return;
                // Profile requests refresh scheduled-room presence only. Keep the
                // signed heartbeat running independently for immediate sessions.
                if (room.HostedSessionId == null)
                    Interlocked.Exchange(ref room.NextRoomStatusCheck, Environment.TickCount64 + 15000);
                byte[] data = await response.Content.ReadAsByteArrayAsync();
                if (data.Length > 512 * 1024) return;
                lock (room.Lock)
                {
                    if (room.Host != requester && !room.Clients.Contains(requester)) return;
                    var current = ProfileMembers(room);
                    // A membership change invalidates the result; next poll gets a fresh projection.
                    if (current.Count != members.Count) return;
                    foreach (var m in members) if (!current.TryGetValue(m.Key, out var id) || id != m.Value) return;
                    SendPacket(stream, 41, data);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is IOException || ex is ObjectDisposedException) { }
            finally { lock (room.Lock) room.ProfilePending.Remove(requester); }
        });
    }
}
