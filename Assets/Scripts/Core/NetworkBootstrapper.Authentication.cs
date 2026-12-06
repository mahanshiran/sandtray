using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading.Tasks;

namespace Sandplay.Core
{
    public partial class NetworkBootstrapper
    {
        // Coordinated protocol-3 release required. Never automatically fall back to v2.
        public bool UseAuthenticatedRelay = true;
        private int _relayAttempt;
        private void EnqueueCurrentRelay(TcpClient socket, Action action)
        {
            int generation = _relayAttempt;
            EnqueueMain(() =>
            {
                if (generation == _relayAttempt && _isOnline && _relaySocket == socket) action();
            });
        }
        private sealed class RelayLoginRequiredException : IOException
        {
            public RelayLoginRequiredException(string message) : base(message) { }
        }

        private string FetchRelayTicket(string roomCode, int attempt, string clientCodeAccess = null, string hostedSessionId = null)
        {
            var completion = new TaskCompletionSource<string>();
            EnqueueMain(() =>
            {
                if (attempt != _relayAttempt || (!_isOnline && !_isReconnecting) || BackendClient.Instance == null)
                { completion.TrySetException(new IOException("Session connection cancelled.")); return; }
                BackendClient.Instance.RequestRelayTicket(roomCode,
                    ticket =>
                    {
                        if (attempt != _relayAttempt) completion.TrySetException(new IOException("Session connection cancelled."));
                        else completion.TrySetResult(ticket);
                    },
                    error => completion.TrySetException(
                        error.IndexOf("sign in", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        error.IndexOf("account changed", StringComparison.OrdinalIgnoreCase) >= 0
                            ? new RelayLoginRequiredException(error) : new IOException(error)), clientCodeAccess, hostedSessionId);
            });
            if (Task.WaitAny(new Task[] { completion.Task }, 15000) < 0)
                throw new IOException("Session authentication timed out.");
            return completion.Task.GetAwaiter().GetResult();
        }

        internal static string RelayJoinFailureKey(string reason)
        {
            switch (reason)
            {
                case "Room not found": return "join.room_missing";
                case "This live room has closed.": return "join.room_closed";
                case "Room code: This room belongs to another account region.": return "join.room_region";
                case "This room code is not available to your client account.":
                case "Join a session from your schedules.": return "join.client_room_access";
                default: return null;
            }
        }

        private Stream OpenRelayStream(TcpClient socket, string address)
        {
            Stream stream = socket.GetStream();
            try
            {
                stream.ReadTimeout = 10000;
                stream.WriteTimeout = 10000;
                if (UseAuthenticatedRelay)
                {
                    // Platform chain and hostname validation; no permissive callback.
                    var tls = new SslStream(stream, false);
                    stream = tls;
                    tls.AuthenticateAsClient(address, null, SslProtocols.Tls12, true);
                }
                RelayCompatibility.Check(stream, UseAuthenticatedRelay ? 5 : 3);
                return stream;
            }
            catch { stream.Dispose(); socket.Close(); throw; }
        }

        private byte[] RelayControlPayload(string ticket, string roomCode)
        {
            if (!UseAuthenticatedRelay) return roomCode == null ? NetSerializer.WriteCreateRoom() : NetSerializer.WriteJoinRoom(roomCode);
            using var body = new MemoryStream();
            using var writer = new BinaryWriter(body);
            writer.Write(ticket);
            if (roomCode != null) writer.Write(roomCode);
            return body.ToArray();
        }
    }
}
