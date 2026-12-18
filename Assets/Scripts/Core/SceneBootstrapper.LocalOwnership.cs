using System;
using System.Collections;
using Sandplay.Data;
using UnityEngine;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        // Activation preserves originals and requires a process restart before scoped access.
        private void ShowLocalOwnershipPreparation()
        {
            var backend = BackendClient.Instance;
            if (backend == null || !backend.IsLoggedIn || backend.UserId <= 0)
            { ShowClientMessage("report.sign_in"); return; }
            if (System.IO.File.Exists(LocalAccountStorage.Marker(Application.persistentDataPath)))
            { ShowClientMessage("ownership.active"); return; }
            int user = backend.UserId;
            string token = backend.AccessToken;
            var card = ClientDialog(Sandplay.Core.Localization.Text("Prepare local record ownership", "准备本地数据归属"), 780, 760);
            var dialog = _clientDialog;
            bool Current() => dialog != null && _clientDialog == dialog && backend.IsLoggedIn &&
                backend.UserId == user && backend.AccessToken == token;
            var status = ClientText(card, "", 15, .04f, .58f, .92f, .26f, HomeMuted);
            status.richText = false;
            var list = ClientScroll(card, "OwnershipInventory", .03f, .20f, .94f, .36f);
            bool Idle() => _mainMenuPanel != null && _mainMenuPanel.activeInHierarchy &&
                !(SessionManager.Instance?.AutoSaveActive ?? false) &&
                !(SessionRecorder.Instance?.IsRecording ?? false) &&
                !(NetworkBootstrapper.Instance != null && NetworkBootstrapper.Instance.IsOnline);
            var migration = new LocalOwnershipMigration(Application.persistentDataPath, BackendClient.BaseUrl, user, Current);
            LocalOwnershipMigration.Review review = null;
            var prepare = ClientButton(card, Sandplay.Core.Localization.Text("Confirm ownership and prepare copy", "确认归属并准备副本"), .04f, .10f, .92f, .07f, () =>
            {
                if (!Current() || review == null) return;
                if (!Idle()) { status.text = Sandplay.Core.Localization.Text("Return home and end the session first.", "请先返回主页并结束会话。"); return; }
                try
                {
                    migration.Prepare(review);
                    review = null;
                    ClearClientChildren(list);
                    status.text = Sandplay.Core.Localization.Text("Copy prepared. Originals are unchanged. The app still uses the existing local library; account isolation is not enabled yet.", "副本已准备。原始文件未改变。目前应用仍使用旧的本地资料库；账号隔离尚未启用。");
                }
                catch (Exception ex) { status.text = ex.Message; review = null; }
            });
            prepare.interactable = false;
            try
            {
                review = migration.Preview();
                var activationReview = review;
                var activate = ClientButton(card, Sandplay.Core.Localization.Text("Activate account isolation", "启用账号隔离"), .04f, .025f, .92f, .065f, () =>
                {
                    if (!Current() || !Idle()) return;
                    try
                    {
                        migration.Activate(activationReview);
                        LocalAccountStorage.ActivationCompleted();
                    }
                    catch (Exception ex) { status.text = ex.Message; }
                });
                status.text = Localization.Text(
                    "Account: {0} ({1})\nConfirm only if these records belong to this account. Copies include tables, reports, clients, photos, replays and history; originals remain. Preparation does not activate isolation. Activation copies the reviewed library and refreshes the workspace; cloud sync stays off.",
                    "账号：{0}（{1}）\n仅当这些记录属于此账号时确认。将保留原文件，并复制沙盘、报告、客户资料、照片、回放和历史记录。准备副本不会启用账号隔离。启用隔离会复制已检查的资料库并刷新工作区；云同步保持关闭。",
                    backend.UserName, user);
                foreach (string folder in new[] { "Sessions", "Clients", "Thumbnails", "Screenshots", "Reports", "Exports" })
                {
                    int count = 0; long bytes = 0;
                    foreach (var file in review.Files)
                        if (file.Path.StartsWith(folder + "/", StringComparison.Ordinal)) { count++; bytes += file.Bytes; }
                    var row = ClientRow(list, folder, 64);
                    ClientText(row, $"{folder}: {count} files · {bytes / 1048576d:F2} MiB", 16, .03f, .1f, .94f, .8f, HomeText);
                }
                foreach (var file in review.Files)
                {
                    var row = ClientRow(list, "InventoryFile", 48);
                    var label = ClientText(row, file.Path, 13, .03f, .1f, .94f, .8f, HomeMuted);
                    label.richText = false;
                }
                prepare.interactable = review.Files.Length > 0 && Idle();
            }
            catch (Exception ex) { status.text = ex.Message; }
            StartCoroutine(Watch());
            IEnumerator Watch()
            {
                while (dialog != null && _clientDialog == dialog)
                {
                    if (!Current()) { CloseClientDialog(); yield break; }
                    prepare.interactable = review != null && review.Files.Length > 0 && Idle();
                    yield return null;
                }
            }
        }
    }
}
