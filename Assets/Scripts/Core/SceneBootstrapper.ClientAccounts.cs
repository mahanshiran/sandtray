using System;
using System.Collections.Generic;
using System.Linq;
using Sandplay.Data;
using Sandplay.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private Action<ClientAccountLink> AddClientAccountLogin(Transform content, GameObject editor, bool narrow)
        {
            var row = ClientRow(content, "ClientLogin", narrow ? 130 : 78);
            StyleWorkspaceCard(row.GetComponent<Image>());
            var label = ClientText(row, F("Login username", "登录用户名"), 13, .03f, .65f, .94f, .30f, HomeMuted);
            var username = ClientInput(row, "", "", .03f, .12f, .57f, .51f, 150);
            username.name = "LoginUsername";
            username.readOnly = true;
            username.textComponent.richText = false;
            StyleWorkspaceTextField(username);

            var backend = BackendClient.Instance;
            int ownerId = backend.UserId;
            int epoch = LocalAccountStorage.Epoch;
            ClientAccountLink linked = null;
            string loginUsername = null;
            bool Current() => this != null && editor != null && _clientDialog == editor && editor.activeInHierarchy &&
                backend.UserId == ownerId && LocalAccountStorage.Epoch == epoch && linked?.Backend == BackendClient.BaseUrl;
            bool CanRequest() => Current() && ownerId > 0 && backend.IsLoggedIn &&
                backend.IsTherapistAccount && !backend.RequiresSignIn;
            string resetLabel = F("Reset password", "重置密码");
            var reset = ClientButton(row, resetLabel, .63f, .12f, .34f, .51f, () =>
            {
                if (CanRequest() && !string.IsNullOrEmpty(loginUsername))
                    ShowClientPasswordReset(editor.transform, linked.UserId, loginUsername, Current);
            });
            reset.name = "ResetClientPassword";
            StyleWorkspaceAction(reset);
            if (narrow)
            {
                WorkspaceLayout.Top(label.transform, .03f, .97f, 6, 22);
                WorkspaceLayout.Top(username.transform, .03f, .97f, 30, 40);
                WorkspaceLayout.Top(reset.transform, .03f, .97f, 76, 44);
            }

            int request = 0;
            void SetResetAvailable(bool available)
            {
                reset.gameObject.SetActive(available);
                if (narrow) row.GetComponent<LayoutElement>().preferredHeight = available ? 130 : 80;
            }
            var placeholder = (TMP_Text)username.placeholder;
            return account =>
            {
                int pending = ++request;
                linked = account;
                loginUsername = null;
                row.gameObject.SetActive(account?.UserId > 0);
                username.SetTextWithoutNotify("");
                username.interactable = false;
                SetResetAvailable(false);
                if (!row.gameObject.activeSelf) return;
                if (!CanRequest())
                {
                    placeholder.text = !backend.IsLoggedIn || backend.RequiresSignIn
                        ? F("Sign in to view", "登录后查看")
                        : F("Username unavailable", "无法显示用户名");
                    return;
                }
                placeholder.text = F("Loading…", "正在加载…");
                backend.FetchClientAccountLogin(account.UserId, login =>
                {
                    if (!Current() || pending != request) return;
                    loginUsername = login?.username;
                    username.SetTextWithoutNotify(loginUsername ?? "");
                    username.interactable = !string.IsNullOrWhiteSpace(loginUsername);
                    if (!username.interactable) placeholder.text = F("Username unavailable", "无法显示用户名");
                    SetResetAvailable(username.interactable && login.can_reset_password);
                }, _ =>
                {
                    if (Current() && pending == request)
                        placeholder.text = F("Username unavailable", "无法显示用户名");
                });
            };
        }

        private void ShowClientPasswordReset(Transform parent, int clientUserId, string username, Func<bool> isCurrent)
        {
            var overlay = ClientRect(parent, "ClientPasswordReset", 0, 0, 1, 1);
            var backdrop = overlay.gameObject.AddComponent<Image>();
            backdrop.color = new Color(0, 0, 0, HomeIsLight ? .42f : .72f);
            DialogBackdrop.Apply(backdrop);
            var card = ClientRect(overlay, "Card", .5f, .5f, 0, 0);
            PlaceWorkspaceDialog(card, 460, 290, centerOnPhone: true);
            StyleWorkspaceCard(card.gameObject.AddComponent<Image>());

            var heading = ClientText(card, F("Reset password", "重置密码"), 23, .06f, .79f, .88f, .16f, HomeText);
            heading.fontStyle = FontStyles.Bold;
            var accountName = ClientText(card, username, 15, .06f, .69f, .88f, .10f, HomeMuted);
            accountName.richText = false;
            accountName.enableWordWrapping = false;
            accountName.overflowMode = TextOverflowModes.Ellipsis;
            var password = ClientInput(card, "", F("New password", "新密码"), .06f, .48f, .66f, .16f, 128);
            password.name = "NewClientPassword";
            password.contentType = TMP_InputField.ContentType.Password;
            StyleWorkspaceTextField(password);
            var status = ClientText(card, F("This signs the client out on their devices. Share the new password with them.",
                "此操作将退出该来访者在各设备上的登录。请将新密码告知来访者。"), 13, .06f, .24f, .88f, .20f, HomeMuted);
            status.alignment = TextAlignmentOptions.MidlineLeft;
            status.richText = false;
            var show = ClientButton(card, F("Show", "显示"), .74f, .48f, .20f, .16f, null);
            StyleWorkspaceAction(show);
            show.onClick.AddListener(() =>
            {
                bool reveal = password.inputType == TMP_InputField.InputType.Password;
                password.inputType = reveal ? TMP_InputField.InputType.Standard : TMP_InputField.InputType.Password;
                password.ForceLabelUpdate();
                show.GetComponentInChildren<TMP_Text>().text = reveal ? F("Hide", "隐藏") : F("Show", "显示");
            });

            bool busy = false;
            void Close()
            {
                if (busy) return;
                password.SetTextWithoutNotify("");
                overlay.gameObject.SetActive(false);
                if (Application.isPlaying) Destroy(overlay.gameObject);
                else DestroyImmediate(overlay.gameObject);
            }
            var cancel = ClientButton(card, "dialog.cancel", .06f, .055f, .42f, .15f, Close);
            StyleWorkspaceAction(cancel);
            var confirm = ClientButton(card, F("Reset password", "重置密码"), .52f, .055f, .42f, .15f, null, true);
            StyleWorkspaceAction(confirm, true);
            confirm.interactable = false;
            password.onValueChanged.AddListener(value => confirm.interactable = !busy && !string.IsNullOrWhiteSpace(value));
            confirm.onClick.AddListener(() =>
            {
                var backend = BackendClient.Instance;
                if (busy || !isCurrent() || string.IsNullOrWhiteSpace(password.text)) return;
                if (!backend.IsLoggedIn || backend.RequiresSignIn)
                {
                    status.text = F("Sign in again to reset the password.", "请重新登录以重置密码。");
                    return;
                }
                busy = true;
                confirm.interactable = cancel.interactable = show.interactable = password.interactable = false;
                password.inputType = TMP_InputField.InputType.Password;
                password.ForceLabelUpdate();
                show.GetComponentInChildren<TMP_Text>().text = F("Show", "显示");
                status.text = F("Resetting password…", "正在重置密码…");
                backend.ResetClientAccountPassword(clientUserId, password.text, () =>
                {
                    if (overlay == null || !isCurrent()) return;
                    busy = false;
                    password.SetTextWithoutNotify("");
                    password.gameObject.SetActive(false);
                    show.gameObject.SetActive(false);
                    confirm.gameObject.SetActive(false);
                    status.text = F("Password reset. The client can sign in with the new password.", "密码已重置。来访者可使用新密码登录。");
                    cancel.GetComponentInChildren<TMP_Text>().text = Localization.Get("dialog.ok");
                    cancel.interactable = true;
                }, error =>
                {
                    if (overlay == null || !isCurrent()) return;
                    busy = false;
                    confirm.interactable = cancel.interactable = show.interactable = password.interactable = true;
                    status.text = error;
                });
            });
            overlay.gameObject.AddComponent<KeyboardFocusScope>().Configure(true, Close);
            overlay.gameObject.AddComponent<KeyboardAwareLayout>().Configure(password, (size, keyboard) =>
            {
                card.anchoredPosition = new Vector2(0, Mathf.Min(keyboard * .5f,
                    Mathf.Max(0, (size.y - card.rect.height) * .5f - 8)));
            });
        }

        private void ShowNewClientAccount(Transform parent, Action<FriendPerson> selected, IReadOnlyList<ClientAccountLink> pending = null)
        {
            var backend = BackendClient.Instance;
            if (!backend.IsTherapistAccount) return;
            int user = backend.UserId;
            int epoch = Sandplay.Data.LocalAccountStorage.Epoch;
            bool standalone = parent == null;
            bool hasPending = pending?.Count > 0;
            Transform box, overlay;
            if (standalone)
            {
                box = ClientDialog(F("New account", "新建账号"), 620, hasPending ? 520 : 480);
                overlay = box.parent;
            }
            else
            {
                overlay = ClientRect(parent, "NewClientAccount", 0, 0, 1, 1);
                overlay.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, HomeIsLight ? .42f : .72f);
                var card = ClientRect(overlay, "Card", .5f, .5f, 0, 0);
                PlaceWorkspaceDialog(card, 620, 480);
                StyleWorkspaceCard(card.gameObject.AddComponent<Image>());
                ClientText(card, F("New account", "新建账号"), 24, .06f, .85f, .88f, .10f, HomeText);
                box = card;
            }
            var ownerDialog = _clientDialog;
            ClientText(box, F("Username (email optional)", "用户名（无需邮箱）"), 13, .06f, .73f, .88f, .07f, HomeMuted);
            var username = ClientInput(box, "", "", .06f, .60f, .88f, .12f, 150);
            username.name = "ClientUsername";
            ClientText(box, F("Password", "密码"), 13, .06f, .49f, .88f, .07f, HomeMuted);
            var password = ClientInput(box, "", "", .06f, .36f, .88f, .12f, 128);
            password.name = "ClientPassword";
            password.contentType = TMPro.TMP_InputField.ContentType.Password;
            var status = ClientText(box, F("Share these credentials with your client so they can sign in.",
                "请将账号和密码告知来访者，以便其登录。"), 12, .06f, hasPending ? .24f : .17f, .88f, hasPending ? .10f : .16f, HomeMuted);
            bool busy = false;
            bool Current() => this != null && overlay != null && overlay.gameObject.activeInHierarchy &&
                ownerDialog == _clientDialog && backend.UserId == user && epoch == Sandplay.Data.LocalAccountStorage.Epoch;
            void Close()
            {
                password.text = "";
                if (standalone) { CloseClientDialog(); return; }
                overlay.gameObject.SetActive(false);
                if (Application.isPlaying) Destroy(overlay.gameObject);
                else DestroyImmediate(overlay.gameObject);
            }
            void Cancel() { if (!busy) Close(); }
            var focus = overlay.GetComponent<Sandplay.UI.KeyboardFocusScope>() ?? overlay.gameObject.AddComponent<Sandplay.UI.KeyboardFocusScope>();
            focus.Configure(true, Cancel);
            if (standalone)
            {
                var close = box.Find("Close").GetComponent<Button>();
                close.onClick.RemoveAllListeners();
                close.onClick.AddListener(Cancel);
            }
            var cancel = ClientButton(box, "dialog.cancel", .06f, .04f, .40f, .10f, Cancel);
            StyleWorkspaceAction(cancel);
            Button recovery = null;
            if (hasPending)
            {
                recovery = ClientButton(box, "clients.unfinished_profiles", .06f, .15f, .88f, .085f, () =>
                {
                    if (busy || !Current()) return;
                    ShowUnfinishedClientProfiles(overlay, pending, account =>
                    {
                        if (!Current()) return;
                        Close();
                        ShowAuthorizedClientEditor(null, account);
                    });
                });
                StyleWorkspaceAction(recovery);
            }
            Button create = null;
            void SetBusy(bool value)
            {
                busy = value;
                create.interactable = !value;
                if (recovery != null) recovery.interactable = !value;
            }
            create = ClientButton(box, F("Create account", "创建账号"), .52f, .04f, .42f, .10f, () =>
            {
                if (busy || !Current()) return;
                if (string.IsNullOrWhiteSpace(username.text) || string.IsNullOrEmpty(password.text))
                {
                    status.text = F("Enter a username and password.", "请输入用户名和密码。");
                    return;
                }
                SetBusy(true);
                status.text = F("Creating account…", "正在创建账号…");
                backend.CreateClientAccount(username.text.Trim(), password.text, person =>
                {
                    if (!Current()) return;
                    if (person == null || person.id <= 0 || (string.IsNullOrWhiteSpace(person.friend_code) && string.IsNullOrWhiteSpace(person.code)))
                    {
                        SetBusy(false);
                        status.text = F("The client account details could not be loaded.", "无法加载来访者账号信息。");
                        return;
                    }
                    FriendsClient.Instance.Refresh();
                    Close();
                    selected(person);
                }, error =>
                {
                    if (!Current()) return;
                    SetBusy(false);
                    status.text = error;
                });
            }, true);
            StyleWorkspaceAction(create, true);
        }

        private void ShowUnfinishedClientProfiles(Transform parent, IReadOnlyList<ClientAccountLink> pending,
            Action<ClientAccountLink> selected)
        {
            var overlay = ClientRect(parent, "UnfinishedClientProfiles", 0, 0, 1, 1);
            var backdrop = overlay.gameObject.AddComponent<Image>();
            backdrop.color = new Color(0, 0, 0, HomeIsLight ? .42f : .72f);
            var box = ClientRect(overlay, "Card", .5f, .5f, 0, 0);
            PlaceWorkspaceDialog(box, 560, 410);
            StyleWorkspaceCard(box.gameObject.AddComponent<Image>());
            var title = ClientText(box, Localization.Get("clients.unfinished_profiles"), 23, .06f, .82f, .88f, .13f, HomeText);
            title.fontStyle = TMPro.FontStyles.Bold;
            var list = ClientScroll(box, "Accounts", .06f, .20f, .88f, .58f);

            foreach (var account in pending)
            {
                var row = ClientRow(list, "UnfinishedProfile", 58);
                var name = ClientText(row, string.IsNullOrWhiteSpace(account.DisplayName) ? account.AccountCode : account.DisplayName,
                    15, .045f, .08f, .51f, .84f, HomeText);
                name.enableWordWrapping = false;
                var finish = ClientButton(row, "clients.finish_profile", .59f, .14f, .38f, .72f, () => selected(account), true);
                StyleWorkspaceAction(finish, true);
            }

            void Close()
            {
                overlay.gameObject.SetActive(false);
                if (Application.isPlaying) Destroy(overlay.gameObject);
                else DestroyImmediate(overlay.gameObject);
            }
            overlay.gameObject.AddComponent<Sandplay.UI.KeyboardFocusScope>().Configure(true, Close);
            StyleWorkspaceAction(ClientButton(box, "dialog.cancel", .06f, .045f, .40f, .11f, Close));
        }

        // A nested picker keeps all unsaved therapist fields intact.
        private void ShowClientAccountPicker(Transform parent, bool friends, Action<FriendPerson> selected)
        {
            if(friends && !BackendClient.Instance.ExternalContactsAllowed)return;
            var overlay = ClientRect(parent, "ClientAccountPicker", 0, 0, 1, 1);
            overlay.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .72f);
            Sandplay.UI.DialogBackdrop.Apply(overlay.GetComponent<Image>());
            var box = ClientRect(overlay, "Card", .5f, .5f, 0, 0);
            PlaceWorkspaceDialog(box, 620, friends ? 398 : 560);
            StyleWorkspaceCard(box.gameObject.AddComponent<Image>());
            var service = FriendsClient.Instance;
            service.EnsureAccount();
            int epoch = Sandplay.Data.LocalAccountStorage.Epoch;
            int generation = service.Generation;
            bool Current() => this != null && overlay != null && overlay.gameObject.activeInHierarchy &&
                epoch == Sandplay.Data.LocalAccountStorage.Epoch && generation == service.Generation;
            void Close() { overlay.gameObject.SetActive(false); if (Application.isPlaying) Destroy(overlay.gameObject); else DestroyImmediate(overlay.gameObject); }
            ClientText(box, friends ? F("Choose a friend", "选择好友") : F("Search account ID", "搜索账号 ID"), 22,
                .05f, friends ? .83f : .86f, .90f, .10f, HomeText);
            var status = ClientText(box, "", 13, .05f, friends ? .68f : .59f, .90f, friends ? .09f : .11f, HomeMuted);
            var list = ClientScroll(box, "Accounts", .05f, friends ? .22f : .16f, .90f, .42f);
            ClientButton(box, "dialog.cancel", friends ? .70f : .60f, .035f, friends ? .25f : .35f, friends ? .11f : .08f, Close);
            void Result(FriendPerson person)
            {
                if (person == null || person.user_type != "client" || person.id <= 0 ||
                    person.id == BackendClient.Instance.UserId || string.IsNullOrWhiteSpace(person.code)) return;
                var row = ClientRow(list, "AccountResult", 64);
                var avatar = ClientRect(row, "Avatar", 0, .5f, 0, 0);
                avatar.pivot = new Vector2(0, .5f);
                avatar.anchoredPosition = new Vector2(10, 0);
                avatar.sizeDelta = new Vector2(40, 40);
                var circle = avatar.gameObject.AddComponent<Image>();
                circle.sprite = Sandplay.UI.SessionAvatars.Circle();
                circle.color = new Color(.28f,.39f,.52f);
                var initial = string.IsNullOrWhiteSpace(person.name) ? "?" :
                    System.Globalization.StringInfo.GetNextTextElement(person.name.Trim()).ToUpperInvariant();
                var avatarLabel = ClientText(avatar, initial, 16, 0, 0, 1, 1, Color.white);
                avatarLabel.alignment = TMPro.TextAlignmentOptions.Center;
                avatar.gameObject.AddComponent<Sandplay.UI.AccountAvatar>().SetPerson(person.id, person.avatar_url, avatarLabel);
                var name = ClientText(row, person.name, 15, 0, .1f, 1, .8f, HomeText);
                name.rectTransform.offsetMin = new Vector2(62, 0);
                name.rectTransform.offsetMax = new Vector2(-132, 0);
                name.enableWordWrapping = false;
                name.overflowMode = TMPro.TextOverflowModes.Ellipsis;
                name.richText = false;
                ClientButton(row, F("Add", "添加"), .84f, .15f, .13f, .70f, () =>
                {
                    if (!Current()) return;
                    selected(person);
                    Close();
                }, true);
            }
            if (!BackendClient.Instance.IsLoggedIn)
            {
                status.text = F("Sign in to search accounts or choose friends. Manual clients can be saved offline.", "登录后可搜索账号或选择好友。手动来访者可离线保存。");
                return;
            }
            if (friends)
            {
                status.text = F("Loading friends…", "正在加载好友…");
                service.Request<FriendsState>("state/", null, state =>
                {
                    if (!Current()) return;
                    var people = (state.people ?? new FriendPerson[0]).Where(p => p != null && p.user_type == "client" && p.state == "accepted")
                        .OrderBy(p => p.name).ToList();
                    box.sizeDelta = new Vector2(box.sizeDelta.x, Mathf.Min(240 + Mathf.Clamp(people.Count, 1, 3) * 68, ((RectTransform)overlay).rect.height - 24));
                    foreach (var person in people) Result(person);
                    status.text = list.childCount == 0 ? F("No added friends. Use account ID search instead.", "暂无已添加好友，可通过账号 ID 搜索。") : F("Choose an account, then review and save the client form.", "选择账号后，请检查并保存来访者表单。");
                }, error => { if (Current()) status.text = error; });
            }
            else
            {
                var code = ClientInput(box, "", F("6-letter account ID", "6 位字母账号 ID"), .05f, .73f, .59f, .09f, 6);
                bool busy = false;
                ClientButton(box, F("Search", "搜索"), .68f, .73f, .27f, .09f, () =>
                {
                    if (busy) return;
                    string id = code.text.Trim().ToUpperInvariant();
                    ClearClientChildren(list);
                    if (id.Length != 6 || id.Any(c => c < 'A' || c > 'Z'))
                    { status.text = F("Enter the 6-letter account ID.", "请输入 6 位字母账号 ID。"); return; }
                    busy = true;
                    status.text = F("Searching…", "正在搜索…");
                    service.Request<FriendPerson>("search/?code=" + Uri.EscapeDataString(id), null, person =>
                    {
                        if (!Current()) return;
                        busy = false;
                        Result(person);
                        status.text = list.childCount == 0 ? F("No eligible account found.", "未找到可用账号。") : F("Check the name and ID before selecting.", "选择前请核对姓名和 ID。");
                    }, error => { if (Current()) { busy = false; status.text = error; } });
                });
            }
        }
    }
}
