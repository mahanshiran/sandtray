#if UNITY_INCLUDE_TESTS
using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Sandplay.Core;
using Sandplay.Data;
using UnityEngine;

public class SessionRoleRoutingTests
{
    [Test]
    public void HostedRoomCodeScopeProtectsScheduledAndClientAssignedBoards()
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        var root = new GameObject("RoomCodeScopeTest");
        var backend = BackendClient.Instance;
        var userType = typeof(BackendClient).GetProperty("UserType");
        string previousType = backend.UserType, previousOrganization = backend.ActiveHostingOrganizationId;
        var instance = typeof(SessionManager).GetProperty("Instance");
        var previousBoard = SessionManager.Instance;
        string directory = Path.Combine(Path.GetTempPath(), "sandtray-room-code-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var scene = root.AddComponent<SceneBootstrapper>();
            var board = root.AddComponent<SessionManager>();
            instance.SetValue(null, board);
            userType.SetValue(backend, "psychologist");
            backend.ActiveHostingOrganizationId = null;
            var scope = typeof(SceneBootstrapper).GetMethod("HostedClientCodeAccess", privateInstance);
            object ReadScope() => scope.Invoke(scene, null);
            Assert.That(ReadScope(), Is.EqualTo("linked"));

            var appointment = typeof(SceneBootstrapper).GetField("_pendingScheduleStartId", privateInstance);
            appointment.SetValue(scene, "scheduled-session");
            Assert.That(ReadScope(), Is.Null);
            appointment.SetValue(scene, null);
            board.CurrentOrganizationId = "restricted-organization";
            Assert.That(ReadScope(), Is.Null);
            board.CurrentOrganizationId = null;

            var store = new ClientRecordStore(directory);
            typeof(SceneBootstrapper).GetField("_clientStore", privateInstance).SetValue(scene, store);
            board.CurrentClientId = "unlinked-record";
            Assert.That(ReadScope(), Is.Null);
            var client = store.Save(new ClientRecord { Name = "Client", Account = new ClientAccountLink {
                UserId = 42, AccountCode = "ABCDEF", Backend = (string)typeof(BackendClient).GetProperty("BaseUrl",
                    BindingFlags.Static | BindingFlags.NonPublic).GetValue(null) } });
            board.CurrentClientId = client.Id;
            Assert.That(ReadScope(), Is.EqualTo("42"));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
            userType.SetValue(backend, previousType);
            backend.ActiveHostingOrganizationId = previousOrganization;
            instance.SetValue(null, previousBoard);
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Test]
    public void EstablishedRelaySendsKeepaliveWhileUnityMainThreadIsWaiting()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var host = new System.Net.Sockets.TcpClient();
            host.Connect((System.Net.IPEndPoint)listener.LocalEndpoint);
            using var relay = listener.AcceptTcpClient();
            var stream = host.GetStream();
            stream.ReadTimeout = 10000;
            var method = typeof(NetworkBootstrapper).GetMethod("StartRelayHeartbeat",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            using var heartbeat = (System.Threading.Timer)method.Invoke(null, new object[] { stream });
            Assert.That(stream.ReadTimeout, Is.GreaterThan(10000));
            heartbeat.Change(0, System.Threading.Timeout.Infinite);
            var receiver = relay.GetStream();
            receiver.ReadTimeout = 3000;
            using var reader = new System.IO.BinaryReader(receiver);
            Assert.AreEqual(1, reader.ReadInt32());
            Assert.AreEqual((byte)NetMsgType.RelayPing, reader.ReadByte());
        }
        finally { listener.Stop(); }
    }

    [TestCase(-1)]
    [TestCase(0)]
    [TestCase(4097)]
    [TestCase(int.MaxValue)]
    public void RelayControlRejectsInvalidLengthsBeforeReadingBody(int length)
    {
        using var stream = new System.IO.MemoryStream(BitConverter.GetBytes(length));
        Assert.Throws<System.IO.IOException>(() => RelayCompatibility.ReadControlResponse(stream));
        Assert.AreEqual(4, stream.Position);
    }

    [Test]
    public void RelayControlRejectsTruncationAndPreservesValidPayload()
    {
        using var truncated = new System.IO.MemoryStream(new byte[] { 2, 0, 0, 0, 7 });
        Assert.Throws<System.IO.EndOfStreamException>(() => RelayCompatibility.ReadControlResponse(truncated));
        using var valid = new System.IO.MemoryStream(new byte[] { 2, 0, 0, 0, 7, 9 });
        CollectionAssert.AreEqual(new byte[] { 7, 9 }, RelayCompatibility.ReadControlResponse(valid));
    }

    [Test]
    public void RoleMessagePreservesRecipientAndDisplayName()
    {
        string token = Guid.NewGuid().ToString("N");
        var payload = NetworkBootstrapper.WriteSessionRole(PlayerRole.Patient, token, "Client 测试");
        Assert.IsTrue(NetworkBootstrapper.TryReadSessionRole(payload, out var role, out var recipient, out var name));
        Assert.AreEqual(PlayerRole.Patient, role);
        Assert.AreEqual(token, recipient);
        Assert.AreEqual("Client 测试", name);
    }

    [Test]
    public void CompressionRequiresAnExplicitJoinCapability()
    {
        string token = Guid.NewGuid().ToString("N");
        var old = NetworkBootstrapper.WriteSessionRole(PlayerRole.Observer, token, "Client");
        var current = NetworkBootstrapper.WriteSessionRole(PlayerRole.Observer, token, "Client", true);
        Assert.IsTrue(NetworkBootstrapper.TryReadSessionRole(old, out _, out _, out _, out bool oldCapability));
        Assert.IsFalse(oldCapability);
        Assert.IsTrue(NetworkBootstrapper.TryReadSessionRole(current, out _, out _, out _, out bool newCapability));
        Assert.IsTrue(newCapability);
        Assert.IsTrue(NetworkBootstrapper.TryReadSessionRole(current, out _, out string routedToken, out _));
        Assert.AreEqual(token, routedToken);
    }

    [Test]
    public void UntargetedAndMalformedRolesAreRejected()
    {
        Assert.IsFalse(NetworkBootstrapper.TryReadSessionRole(null, out _, out _, out _));
        Assert.IsFalse(NetworkBootstrapper.TryReadSessionRole(new byte[] { 0 }, out _, out _, out _));
        Assert.IsFalse(NetworkBootstrapper.TryReadSessionRole(
            NetworkBootstrapper.WriteSessionRole(PlayerRole.Patient, "not-a-token", "Client"), out _, out _, out _));
    }
}
#endif
