using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sandplay.Core;
using Sandplay.Data;
using UnityEngine;

namespace Sandplay.Tests
{
    public class PersonalClientSyncTests
    {
        static PersonalClientSyncItem Item(string value)
        {
            if(value==null)return null;
            return new PersonalClientSyncItem { id="client", deleted=value=="deleted",
                record_json=value=="deleted"?"":"{\"Name\":\""+value+"\",\"Id\":\"client\"}" };
        }
        [TestCase(null,null,"base",PersonalClientSync.Decision.Download)]
        [TestCase(null,"base",null,PersonalClientSync.Decision.Upload)]
        [TestCase("base","local","base",PersonalClientSync.Decision.Upload)]
        [TestCase("base","base","cloud",PersonalClientSync.Decision.Download)]
        [TestCase("base","local","cloud",PersonalClientSync.Decision.Conflict)]
        [TestCase("base",null,"base",PersonalClientSync.Decision.Upload)]
        [TestCase("base","base","deleted",PersonalClientSync.Decision.Download)]
        [TestCase("base","local","deleted",PersonalClientSync.Decision.Conflict)]
        [TestCase("base",null,"cloud",PersonalClientSync.Decision.Conflict)]
        [TestCase(null,"base","deleted",PersonalClientSync.Decision.Conflict)]
        [TestCase("base","cloud","cloud",PersonalClientSync.Decision.Equal)]
        [TestCase("base",null,"deleted",PersonalClientSync.Decision.Equal)]
        [TestCase(null,null,"deleted",PersonalClientSync.Decision.Equal)]
        [TestCase(null,"local","cloud",PersonalClientSync.Decision.Conflict)]
        public void MergePreservesOfflineChangesAndDeletionHistory(string baseline,string local,string remote,PersonalClientSync.Decision expected)
        { Assert.AreEqual(expected,PersonalClientSync.Decide(Item(baseline),Item(local),Item(remote))); }

        [Test] public void DifferentPhotosConflictEvenWhenTextMatches()
        {
            var baseline=Item("base");var local=Item("base");var remote=Item("base");
            local.photo_base64="local";remote.photo_base64="remote";
            Assert.AreEqual(PersonalClientSync.Decision.Conflict,PersonalClientSync.Decide(baseline,local,remote));
        }

        [Test]
        public void DefaultRecipientSelectionDoesNotQueueAnUploadForAnOlderProfile()
        {
            var store = new ClientRecordStore(Path.GetTempPath());
            var record = new ClientRecord { Id = "client", Name = "Client", Email = "client@example.com",
                ReportReceiver = new ClientReportReceiver { ClientSelf = false, Name = "Parent", Email = "parent@example.com",
                    Phone = "555-0101", Relationship = "father" } };
            var local = PersonalClientSync.Snapshot(store, record);
            var legacy = JObject.Parse(local.record_json);
            ((JObject)legacy["ReportReceiver"]).Remove("IncludeClient");
            var cloud = new PersonalClientSyncItem { id = record.Id, record_json = legacy.ToString() };

            Assert.That(PersonalClientSync.Decide(cloud, local, cloud), Is.EqualTo(PersonalClientSync.Decision.Equal));
            Assert.That(JObject.Parse(local.record_json)["ReportReceiver"]["IncludeClient"], Is.Null);
            legacy["ReportReceiver"]["IncludeClient"] = false;
            cloud.record_json = legacy.ToString();
            Assert.That(PersonalClientSync.Same(cloud, local), Is.True);

            record.ReportReceiver.IncludeClient = true;
            local = PersonalClientSync.Snapshot(store, record);
            Assert.That(PersonalClientSync.Decide(cloud, local, cloud), Is.EqualTo(PersonalClientSync.Decision.Upload));
            Assert.That((bool)JObject.Parse(local.record_json)["ReportReceiver"]["IncludeClient"], Is.True);
        }

        [TestCase("")]
        [TestCase(",\"ReportReceiver\":null")]
        public void LegacyProfileWithoutAReportReceiverCanSyncWithoutAnEmail(string receiverField)
        {
            var store = new ClientRecordStore(Path.GetTempPath());
            var record = JsonUtility.FromJson<ClientRecord>("{\"Id\":\"client\",\"Name\":\"Client\"" + receiverField + "}");
            record.CreatedAt = "2025-03-01T08:00:00.0000000Z";
            var local = PersonalClientSync.Snapshot(store, record);

            Assert.That(JObject.Parse(local.record_json)["ReportReceiver"], Is.Null);
            Assert.That(local.record_json, Does.Contain(record.CreatedAt));
            var legacy = new PersonalClientSyncItem { id = record.Id, record_json = JsonUtility.ToJson(record) };
            Assert.That(PersonalClientSync.Same(legacy, local), Is.True);

            record.ReportReceiver = new ClientReportReceiver { Email = "parent@example.com" };
            Assert.That((string)JObject.Parse(PersonalClientSync.Snapshot(store, record).record_json)["ReportReceiver"]["Email"],
                Is.EqualTo("parent@example.com"));
        }

        [Test]
        public void GenderSyncsWhenSelectedAndMissingValuesMatchOlderProfiles()
        {
            var store = new ClientRecordStore(Path.GetTempPath());
            var record = new ClientRecord { Id = "client", Name = "Client" };
            var older = Item("Client");
            var oldFields = JObject.Parse(PersonalClientSync.Snapshot(store, record).record_json);
            oldFields.Remove("Gender");
            older.record_json = oldFields.ToString();

            record.Gender = "";
            Assert.That(PersonalClientSync.Same(older, PersonalClientSync.Snapshot(store, record)), Is.True);
            record.Gender = "female";
            var snapshot = PersonalClientSync.Snapshot(store, record);
            Assert.That(PersonalClientSync.Decide(older, snapshot, older), Is.EqualTo(PersonalClientSync.Decision.Upload));
            Assert.That(JsonUtility.FromJson<ClientRecord>(snapshot.record_json).Gender, Is.EqualTo("female"));
        }

        [Test]
        public void SyncValidationDoesNotEchoPrivateValues()
        {
            var parse = typeof(BackendClient).GetMethod("ClientSyncValidationError", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(parse.Invoke(null, new object[] { "{\"Relationship\":[\"Rejected: private-value\"]}" }),
                Is.EqualTo(Localization.Get("clients.invalid_receiver_relationship")));
            Assert.That(parse.Invoke(null, new object[] { "{\"unexpected\":[\"private-value\"]}" }), Is.Null);
        }

        [Test]
        public void ScheduleRequiresAcknowledgedSelectedProfilesEvenWhenOtherClientsHaveUnsyncedChanges()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            string directory = Path.Combine(Path.GetTempPath(), "schedule-sync-" + Guid.NewGuid().ToString("N"));
            var root = new GameObject("Scheduling client sync");
            try
            {
                var service = root.AddComponent<PersonalClientSyncClient>();
                var store = new ClientRecordStore(directory);
                var selected = store.Save(new ClientRecord { Name = "Selected client", Email = "old@example.test",
                    Account = new ClientAccountLink { UserId = 42, Backend = "https://example.test", AccountCode = "ABCDEF" } });
                var unrelated = store.Save(new ClientRecord { Name = "Other client" });
                typeof(PersonalClientSyncClient).GetField("store", flags).SetValue(service, store);
                var remote = (Dictionary<string, PersonalClientSyncItem>)typeof(PersonalClientSyncClient).GetField("remote", flags).GetValue(service);
                var confirmed = typeof(PersonalClientSyncClient).GetMethod("HasSyncedProfiles", flags);
                bool IsConfirmed(params string[] ids) => (bool)confirmed.Invoke(service, new object[] { ids, false });

                Assert.That(IsConfirmed(selected.Id), Is.False);
                remote[selected.Id] = PersonalClientSync.Snapshot(store, selected);
                Assert.That(IsConfirmed(selected.Id), Is.True);
                Assert.That(IsConfirmed(selected.Id, unrelated.Id), Is.False);

                selected.Notes = "Unsynced notes";
                selected = store.Save(selected);
                Assert.That(IsConfirmed(selected.Id), Is.True);

                selected.Email = "new@example.test";
                selected = store.Save(selected);
                Assert.That(IsConfirmed(selected.Id), Is.False);
                remote[selected.Id] = PersonalClientSync.Snapshot(store, selected);
                Assert.That(IsConfirmed(selected.Id), Is.True);
                remote[selected.Id].deleted = true;
                Assert.That(IsConfirmed(selected.Id), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }
    }
}
