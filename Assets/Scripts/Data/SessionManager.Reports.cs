using System;
using System.Linq;
using System.IO;
using UnityEngine;
using Sandplay.Core;
namespace Sandplay.Data
{
    public partial class SessionManager
    {
        private static string LiveReviewName(Guid id, bool scheduled) =>
            (scheduled ? "Scheduled live review " : "Hosted live review ") + id.ToString("N");

        internal SessionData SaveLiveReview(SessionRecoveryEntry entry, DateTimeOffset? endedAt = null)
        {
            if (entry == null || !entry.Host || !Guid.TryParse(entry.Id, out var id) ||
                string.IsNullOrEmpty(entry.BoardName)) return null;
            if (string.IsNullOrEmpty(entry.BoardHistoryId) && CurrentBoardName != entry.BoardName) return null;
            var board = ReadSavedData(entry.BoardName, out _, false);
            if (!ValidCheckpointLayout(board) || board.BoardHistoryId != entry.BoardHistoryId) return null;
            if (endedAt.HasValue && (string.IsNullOrEmpty(entry.BoardHistoryId) ||
                !DateTimeOffset.TryParse(board.ModifiedAt, out var modified) || modified > endedAt.Value)) return null;
            var snapshot = new SessionData
            {
                SessionName = LiveReviewName(id, entry.Scheduled),
                ModifiedAt = board.ModifiedAt,
                SandboxWidth = board.SandboxWidth,
                SandboxDepth = board.SandboxDepth,
                CircularTray = board.CircularTray,
                Environment = board.Environment,
                HeightmapResolution = board.HeightmapResolution,
                HeightmapBase64 = board.HeightmapBase64,
                SplatmapBase64 = board.SplatmapBase64,
                PlacedObjects = board.PlacedObjects
            };
            LocalRecordFile.Write(Path.Combine(SavePath, ".live-reviews", snapshot.SessionName + ".json"), JsonUtility.ToJson(snapshot));
            return snapshot;
        }

        internal SessionData LoadLiveReview(string sessionId, bool scheduled)
        {
            if (!Guid.TryParse(sessionId, out var id)) return null;
            string name = LiveReviewName(id, scheduled);
            string path = Path.Combine(SavePath, ".live-reviews", name + ".json");
            var snapshot = ReadValidCopy(path, name) ?? ReadValidCopy(path + ".bak", name);
            return ValidCheckpointLayout(snapshot) ? snapshot : null;
        }

        internal void DeleteLiveReview(string sessionId, bool scheduled)
        {
            if (!Guid.TryParse(sessionId, out var id)) return;
            string directory = Path.Combine(SavePath, ".live-reviews");
            if (!Directory.Exists(directory)) return;
            string path = Path.Combine(directory, LiveReviewName(id, scheduled) + ".json");
            File.Delete(path);
            File.Delete(path + ".bak");
        }

        internal void ApplyLiveReview(SessionData snapshot)
        {
            _boardReady = false;
            ApplySession(snapshot);
            _boardReady = _sandMesh != null && _objectPlacer != null;
        }

        // Older builds preserved failed saves as drafts. Keep them available for recovery.
        public AnalysisReport LoadScheduledReportDraft(string board)
        {
            var current=ReadSavedData(board,out _);
            if(string.IsNullOrWhiteSpace(current?.ScheduledReviewId))return null;
            string path=Path.Combine(SavePath,SanitizeFileName(board)+".json");
            var savedIds=new System.Collections.Generic.HashSet<string>((current.Reports??new System.Collections.Generic.List<AnalysisReport>()).Where(r=>r!=null).Select(r=>r.ReportId));
            savedIds.UnionWith(current.DeletedScheduledReportIds ?? Array.Empty<string>());
            var candidates=Directory.GetFiles(SavePath,Path.GetFileName(path)+".interrupted-*")
                .Where(p=>!p.EndsWith(".write-lock",StringComparison.Ordinal)&&!p.EndsWith(".recovered-ai",StringComparison.Ordinal))
                .OrderByDescending(File.GetLastWriteTimeUtc);
            foreach(var candidatePath in candidates)
            {
                var candidate=ReadValidCopy(candidatePath,board);
                if(candidate?.ScheduledReviewId!=current.ScheduledReviewId ||
                    (!string.IsNullOrWhiteSpace(candidate?.BoardHistoryId)&&candidate.BoardHistoryId!=current.BoardHistoryId))continue;
                var draft=candidate.Reports?.LastOrDefault(r=>r!=null&&r.Source=="manual"&&r.AuthorUserId==BackendClient.Instance.UserId&&
                    !string.IsNullOrWhiteSpace(r.ReportId)&&!string.IsNullOrWhiteSpace(r.ResultText)&&!savedIds.Contains(r.ReportId));
                if(draft!=null)return JsonUtility.FromJson<AnalysisReport>(JsonUtility.ToJson(draft));
            }
            return null;
        }

        public void DeleteSessionAsync(string board, Action saved, Action<string> failed)
        {
            try { DeleteSessionCore(board); }
            catch (Exception ex) { failed?.Invoke(ex.Message); return; }
            saved?.Invoke();
        }

        public void DeleteAnalysisReportAsync(string board, string reportId, Action saved, Action<string> failed)
        {
            try { DeleteAnalysisReportCore(board, reportId); }
            catch (Exception ex) { failed?.Invoke(ex.Message); return; }
            saved?.Invoke();
        }

        public void AppendAnalysisReportAsync(string board, AnalysisReport report, Action saved, Action<string> failed)
        {
            bool persisted;
            try { persisted = AppendAnalysisReport(board, report); }
            catch (Exception ex) { failed?.Invoke(ex.Message); return; }
            if (persisted) saved?.Invoke();
            else failed?.Invoke("Report could not be saved.");
        }
    }
}
