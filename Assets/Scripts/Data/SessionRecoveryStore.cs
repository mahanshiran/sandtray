using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Sandplay.Data
{
    [Serializable]
    internal sealed class SessionRecoveryEntry
    {
        public string Id, BoardName, BoardHistoryId, OrganizationId;
        public bool Scheduled, Host, TherapistMode, WatchOnly, Connected;
    }

    internal sealed class SessionRecoveryStore
    {
        [Serializable]
        private sealed class Journal { public List<SessionRecoveryEntry> Sessions = new(); }

        private readonly string path;
        private readonly Action guard;

        internal SessionRecoveryStore(string directory, string region, int userId, Action guard)
        {
            if (userId <= 0 || (region != "hk" && region != "hz")) throw new ArgumentException("Invalid recovery account.");
            path = Path.Combine(directory, $"session-recovery-{region}-{userId}.json");
            this.guard = guard;
        }

        internal List<SessionRecoveryEntry> Read()
        {
            guard?.Invoke();
            var journal = ReadFile(path) ?? ReadFile(path + ".bak");
            if (journal != null) return journal.Sessions;
            if (File.Exists(path) || File.Exists(path + ".bak")) throw new InvalidDataException("Session recovery data is damaged.");
            return new List<SessionRecoveryEntry>();
        }

        private static Journal ReadFile(string filename)
        {
            if (!File.Exists(filename)) return null;
            try
            {
                var journal = JsonUtility.FromJson<Journal>(File.ReadAllText(filename));
                return journal?.Sessions != null && journal.Sessions.All(item => item != null && Guid.TryParseExact(item.Id, "D", out _))
                    ? journal : null;
            }
            catch (ArgumentException) { return null; }
        }

        internal void Save(SessionRecoveryEntry item)
        {
            var entries = Read();
            entries.RemoveAll(existing => existing.Id == item.Id && existing.Scheduled == item.Scheduled);
            entries.Insert(0, item);
            Write(entries);
        }

        internal void Remove(SessionRecoveryEntry item)
        {
            var entries = Read();
            if (entries.RemoveAll(existing => existing.Id == item.Id && existing.Scheduled == item.Scheduled) > 0)
                Write(entries);
        }

        internal SessionRecoveryEntry FindPreviousHost(string id, bool scheduled)
        {
            guard?.Invoke();
            return ReadFile(path + ".bak")?.Sessions.FirstOrDefault(entry => entry.Host &&
                entry.Id == id && entry.Scheduled == scheduled);
        }

        private void Write(List<SessionRecoveryEntry> entries)
        {
            guard?.Invoke();
            LocalRecordFile.Write(path, JsonUtility.ToJson(new Journal { Sessions = entries }));
        }
    }
}
