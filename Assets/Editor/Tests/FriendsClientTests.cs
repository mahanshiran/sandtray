using NUnit.Framework;
using Sandplay.Core;
using UnityEngine;
namespace Sandplay.Tests
{
    public class FriendsClientTests
    {
        [Test]
        public void ReportPermissionErrorsUseReportSpecificMessages()
        {
            var parser = typeof(FriendsClient).GetMethod("PermissionError",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            string Parse(string path, string body) => (string)parser.Invoke(null, new object[] { path, body });
            const string denied = "{\"detail\":\"This access list does not include reports.share.\"}";

            Assert.That(Parse("reports/deliver/", denied), Is.EqualTo(Localization.Get("report.send_access_denied")));
            Assert.That(Parse("reports/publish/", "<html>Forbidden</html>"), Is.EqualTo(Localization.Get("report.permission_denied")));
            Assert.That(Parse("state/", denied), Is.EqualTo(FriendsClient.Text(
                "This action is not allowed. Refresh your friends list.", "无法执行此操作，请刷新好友列表。")));
        }

        [Test]
        public void AvatarCanBindBeforeAwakeOnHiddenFriendPage()
        {
            var root = new GameObject("Hidden friend avatar", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            root.SetActive(false);
            try
            {
                var avatar = root.AddComponent<Sandplay.UI.AccountAvatar>();
                Assert.DoesNotThrow(() => avatar.SetPerson(1, "", null));
                // Simulate the deferred Awake after configuration, then a refreshed binding.
                typeof(Sandplay.UI.AccountAvatar).GetMethod("Awake", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(avatar, null);
                avatar.SetPerson(2, "", null);
                Assert.AreEqual(1, root.GetComponents<UnityEngine.UI.Mask>().Length);
                Assert.AreEqual(1, root.GetComponentsInChildren<UnityEngine.UI.RawImage>(true).Length);
                var fallback = root.GetComponentInChildren<Sandplay.UI.DefaultAccountAvatar>(true);
                Assert.IsNotNull(fallback);
                Assert.IsFalse(fallback.enabled);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void AccountAvatarLoadsUploadedPhotoWithoutPublicUrlAndClearsOnAccountChange()
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var backend = BackendClient.Instance;
            var user = typeof(BackendClient).GetProperty("UserId");
            var token = typeof(BackendClient).GetProperty("AccessToken");
            int previousUser = backend.UserId;
            string previousToken = backend.AccessToken;
            var root = new GameObject("Account photo", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var original = new Texture2D(8, 8);
            try
            {
                user.SetValue(backend, 801);
                token.SetValue(backend, "profile-photo-test");
                var avatar = root.AddComponent<Sandplay.UI.AccountAvatar>();
                var update = typeof(Sandplay.UI.AccountAvatar).GetMethod("Update", flags);
                avatar.SetPerson(802, "", null);
                ProfileImageCache.Shared.Get(ProfileImageCache.AccountScope, "account-avatar:802",
                    done => done(original.EncodeToPNG(), 60), _ => { });

                update.Invoke(avatar, null);
                var photo = root.GetComponentInChildren<UnityEngine.UI.RawImage>();
                Assert.IsTrue(photo.enabled);
                Assert.AreEqual(8, photo.texture.width);

                user.SetValue(backend, 803);
                update.Invoke(avatar, null);
                Assert.IsFalse(photo.enabled);
                Assert.IsNull(photo.texture);
            }
            finally
            {
                ProfileImageCache.Shared.Clear();
                user.SetValue(backend, previousUser);
                token.SetValue(backend, previousToken);
                Object.DestroyImmediate(original);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void HistoryPrependKeepsReadingPositionAndClampsShortContent()
        {
            float Offset(float old,float added,float content,float viewport)=>(float)typeof(SceneBootstrapper).GetMethod("PreserveFriendScrollOffset",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,new object[]{old,added,content,viewport});
            Assert.AreEqual(420,Offset(120,300,1500,500));
            Assert.AreEqual(120,Offset(120,0,1500,500));
            Assert.AreEqual(0,Offset(120,300,200,500));
            Assert.AreEqual(100,Offset(120,300,600,500));
        }

        [Test]
        public void OldAccountCallbacksCannotReachTheNextAccount()
        {
            var backend=BackendClient.Instance;string token=backend.AccessToken;int user=backend.UserId;
            var root=new GameObject("Friends account test");
            try
            {
                typeof(BackendClient).GetProperty("AccessToken").SetValue(backend,"first-test-token");
                typeof(BackendClient).GetProperty("UserId").SetValue(backend,801);
                var client=root.AddComponent<FriendsClient>();
                System.Action<string> complete=null;bool delivered=false;
                var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                System.Action<string,object,System.Action<string>,System.Action<string>> transport=(path,body,success,failure)=>complete=success;
                typeof(FriendsClient).GetField("TestTransport",flags).SetValue(client,transport);
                client.Request<FriendResult>("state/",null,_=>delivered=true,_=>delivered=true);
                var nonce=client.PrepareMessage("friend","draft").nonce;int generation=client.Generation;
                typeof(BackendClient).GetProperty("UserId").SetValue(backend,802);
                complete("{\"ok\":true}");Assert.IsFalse(delivered);
                client.EnsureAccount();Assert.Greater(client.Generation,generation);
                Assert.IsNull(client.State);Assert.AreNotEqual(nonce,client.PrepareMessage("friend","draft").nonce);
            }
            finally
            {
                typeof(BackendClient).GetProperty("AccessToken").SetValue(backend,token);
                typeof(BackendClient).GetProperty("UserId").SetValue(backend,user);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RefreshDuringAnInFlightReadQueuesOneFollowup()
        {
            var backend=BackendClient.Instance;string token=backend.AccessToken;
            var root=new GameObject("Friends refresh test");
            try
            {
                typeof(BackendClient).GetProperty("AccessToken").SetValue(backend,"test-only-token");
                var client=root.AddComponent<FriendsClient>();
                System.Action<string> complete=null;int requests=0;
                System.Action<string,object,System.Action<string>,System.Action<string>> transport=(path,body,success,failure)=>
                {
                    if(path=="heartbeat/")success("{\"ok\":true}");
                    else {requests++;complete=success;}
                };
                var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                typeof(FriendsClient).GetField("TestTransport",flags).SetValue(client,transport);
                client.Refresh();client.Refresh();client.Refresh();Assert.AreEqual(1,requests);
                complete("{\"me\":{\"id\":1},\"people\":[],\"blocked\":[]}");
                Assert.AreEqual(0f,typeof(FriendsClient).GetField("nextPoll",flags).GetValue(client));
                client.Refresh();Assert.AreEqual(2,requests);
                complete("{\"me\":{\"id\":1},\"people\":[],\"blocked\":[]}");
                Assert.IsFalse((bool)typeof(FriendsClient).GetField("refreshQueued",flags).GetValue(client));
            }
            finally
            {
                typeof(BackendClient).GetProperty("AccessToken").SetValue(backend,token);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ChatUnreadEventsWorkWithoutAConversationView()
        {
            var backend = BackendClient.Instance;
            string token = backend.AccessToken;
            int user = backend.UserId;
            var root = new GameObject("Global unread test");
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            try
            {
                typeof(BackendClient).GetProperty("AccessToken").SetValue(backend, "chat-test-token");
                typeof(BackendClient).GetProperty("UserId").SetValue(backend, 801);
                var service = root.AddComponent<FriendsClient>();
                var seen = new System.Collections.Generic.List<long>();
                service.NewUnread += people => seen.Add(people[0].latest_unread_id);
                string snapshot = "";
                System.Action<string, object, System.Action<string>, System.Action<string>> transport =
                    (path, _, succeeded, failed) => succeeded(path == "heartbeat/" ? "{\"ok\":true}" : snapshot);
                typeof(FriendsClient).GetField("TestTransport", flags).SetValue(service, transport);

                void Refresh(int count, long newest, string state = "accepted")
                {
                    snapshot = JsonUtility.ToJson(new FriendsState
                    {
                        me = new FriendPerson { id = backend.UserId },
                        people = new[] { new FriendPerson { id = 900, code = "peer", unread = count, latest_unread_id = newest, state = state } }
                    });
                    service.Refresh();
                    Assert.That(service.State.people[0].unread, Is.EqualTo(count));
                }

                Refresh(1, 10); // Seed the badge without alerting for existing unread history.
                Refresh(1, 11); // The other device read an older message before a new one arrived.
                Refresh(1, 11);
                Refresh(0, 0);
                Refresh(1, 0); // Older servers still report unread counts.
                Refresh(4, 12, "pending");
                typeof(BackendClient).GetProperty("UserId").SetValue(backend, 802);
                Refresh(3, 20);
                typeof(BackendClient).GetProperty("AccessToken").SetValue(backend, "renewed-chat-test-token");
                Refresh(3, 21);
                CollectionAssert.AreEqual(new long[] { 11, 0, 21 }, seen);
            }
            finally
            {
                typeof(BackendClient).GetProperty("AccessToken").SetValue(backend, token);
                typeof(BackendClient).GetProperty("UserId").SetValue(backend, user);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AmbiguousSendRetainsNonceUntilMatchingConfirmation()
        {
            var root=new GameObject("Friends retry test");
            try
            {
                var client=root.AddComponent<FriendsClient>();
                var first=client.PrepareMessage("alice","hello");
                Assert.AreEqual(first.nonce,client.PrepareMessage("alice","hello").nonce);
                Assert.AreNotEqual(first.nonce,client.PrepareMessage("bob","hello").nonce);
                client.ConfirmMessage("alice","unrelated-response");
                Assert.AreEqual(first.nonce,client.PrepareMessage("alice","hello").nonce);
                client.ConfirmMessage("alice",first.nonce);
                var next=client.PrepareMessage("alice","hello");
                Assert.AreNotEqual(first.nonce,next.nonce);
                Assert.AreNotEqual(next.nonce,client.PrepareMessage("alice","different message").nonce);
            }
            finally{Object.DestroyImmediate(root);}
        }
    }
}
