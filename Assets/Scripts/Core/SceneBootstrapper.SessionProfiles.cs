using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Sandplay.UI;
namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private void CreateSessionAvatars(Transform row)
        {
            var group = new GameObject("Session avatars", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            group.transform.SetParent(row, false);
            var layout=group.GetComponent<HorizontalLayoutGroup>();
            layout.spacing=6; layout.childControlWidth=layout.childControlHeight=true;
            layout.childForceExpandWidth=layout.childForceExpandHeight=false;
            var avatars=group.AddComponent<SessionAvatars>();
            avatars.Font=GetUIFont(); avatars.OpenProfile=OpenSessionProfile;
            avatars.LocalPhoto = SessionClientPhoto;
        }
        private (byte[] bytes, bool suppressAccountPhoto) SessionClientPhoto(SessionProfile profile)
        {
            if (profile.user_id <= 0 || !CanUsePersonalClientDirectory) return default;
            var record = FindAvatarClient(LoadScheduleClientRecords(), profile.user_id);
            return (ReadClientAvatarPhoto(record?.PhotoFile), record?.AccountPhotoSuppressed == true);
        }
        internal static List<KeyValuePair<string,string>> SessionProfileFields(SessionProfile profile)
        {
            var result=new List<KeyValuePair<string,string>>();
            void Add(string label,string value) { if(!string.IsNullOrWhiteSpace(value) && value.Trim()!="null") result.Add(new KeyValuePair<string,string>(label,value.Trim())); }
            string Values(string[] values) => values == null ? "" : string.Join(", ",Array.FindAll(values,v=>!string.IsNullOrWhiteSpace(v) && v!="null"));
            Add("Name",profile.name);
            if(profile.user_type!="psychologist" || profile.therapist==null) return result;
            var p=profile.therapist;
            Add("Professional display name",p.display_name); Add("Professional title",p.professional_title);
            Add("About your practice",p.bio); Add("Practice name",p.practice_name);
            Add("Areas of practice (comma separated)",Values(p.specialties));
            Add("Therapeutic approaches (comma separated)",Values(p.approaches));
            Add("Languages (comma separated)",Values(p.languages)); Add("Age groups (comma separated)",Values(p.age_groups));
            Add("Professional email",p.professional_email); Add("Professional phone (include country code)",p.professional_phone);
            Add("Website (https://…)",p.website); Add("Country code (for example CN, US, GB)",p.country);
            Add("State / province / region",p.region); Add("City",p.city); Add("Time zone (for example Asia/Shanghai)",p.timezone);
            if(p.session_formats!=null) foreach(var format in p.session_formats)
                if(format=="in_person" || format=="online" || format=="phone") Add("Session format",Localization.Get(format=="in_person"?"In person":format=="online"?"Online":"Phone"));
            Add("Accessibility and accommodations",p.accessibility); Add("Fees, currency and payment information",p.fees_information);
            if(p.qualifications!=null) foreach(var q in p.qualifications)
            {
                if(q==null) continue;
                Add("Qualification / licence / registration",q.title);Add("Training institution",q.institution);
                Add("Issuing or regulatory body",q.issuing_body);Add("Registration / membership number",q.registration_number);
                Add("Credential country code",q.country);Add("Credential state / province / region",q.region);
                Add("Valid from (YYYY-MM-DD)",q.valid_from);Add("Valid until (YYYY-MM-DD)",q.valid_until);
            }
            return result;
        }
        private Transform OpenProfileDialog(Func<bool> stillAvailable = null)
        {
            string title = F("Profile", "个人资料");
            GameObject overlay;
            Transform box;
            Action close;
            if (_clientDialog == null)
            {
                box = ClientDialog(title, 650, 760);
                overlay = _clientDialog;
                close = () => { if (_clientDialog == overlay) CloseClientDialog(); };
            }
            else
            {
                overlay = ClientRect(_clientDialog.transform, "ParticipantProfile", 0, 0, 1, 1).gameObject;
                close = () =>
                {
                    if (overlay == null) return;
                    overlay.SetActive(false);
                    if (Application.isPlaying) Destroy(overlay); else DestroyImmediate(overlay);
                };
                box = WorkspaceDialogFrame(overlay, title, 650, 760, false, false, close);
            }
            string scope = ProfileImageCache.AccountScope;
            StartCoroutine(WatchAccess());
            return box;

            IEnumerator WatchAccess()
            {
                while (overlay != null && overlay.activeInHierarchy)
                {
                    if (scope != ProfileImageCache.AccountScope || (stillAvailable != null && !stillAvailable()))
                    {
                        close();
                        yield break;
                    }
                    yield return new WaitForSecondsRealtime(.25f);
                }
            }
        }

        private void OpenSessionProfile(SessionProfile profile)
        {
            var net = NetworkBootstrapper.Instance;
            bool InRoom() => net != null && net == NetworkBootstrapper.Instance && net.IsOnline &&
                Array.Exists(net.LiveProfiles, p => p.token == profile.token);
            if (InRoom()) DrawUserProfile(OpenProfileDialog(InRoom), profile, SessionClientPhoto(profile));
        }

        private void BindProfileTap(Graphic graphic, Action open)
        {
            graphic.raycastTarget = true;
            var button = graphic.gameObject.AddComponent<Button>();
            button.targetGraphic = graphic;
            button.onClick.AddListener(() => open());
        }

        private void BindScheduledProfile(RectTransform avatar, TMP_Text name, ScheduledSession item, int viewerId)
        {
            if (viewerId <= 0 || (viewerId != item.therapist_id && viewerId != item.client_id)) return;
            void Open() => OpenScheduledProfile(item, viewerId);
            var target = avatar.GetComponent<Image>();
            if (target == null)
            {
                target = avatar.gameObject.AddComponent<Image>();
                target.color = Color.clear;
            }
            BindProfileTap(target, Open);
            name.fontStyle |= FontStyles.Underline;
            BindProfileTap(name, Open);
        }

        private void OpenScheduledProfile(ScheduledSession item, int viewerId)
        {
            var backend = BackendClient.Instance;
            if (!backend.IsLoggedIn || backend.UserId != viewerId) return;
            bool viewingClient = item.therapist_id == viewerId;
            int otherId = viewingClient ? item.client_id : item.therapist_id;
            var record = viewingClient && string.IsNullOrEmpty(item.organization_id) && string.IsNullOrEmpty(item.organization_client_id)
                ? ScheduledClientRecord(item, viewerId, LoadScheduleClientRecords()) : null;
            var photo = (ReadClientAvatarPhoto(record?.PhotoFile), record?.AccountPhotoSuppressed == true);
            var box = OpenProfileDialog();
            var status = ClientText(box, F("Loading profile…", "正在加载资料…"), 17, .05f, .63f, .90f, .12f, HomeMuted);
            bool Current() => box != null && box.gameObject.activeInHierarchy && backend.UserId == viewerId;
            void Show(SessionProfile profile)
            {
                if (!Current()) return;
                if (profile == null || profile.user_id != otherId) { Unavailable(); return; }
                status.gameObject.SetActive(false);
                DrawUserProfile(box, profile, photo);
            }
            void Unavailable()
            {
                if (!Current()) return;
                var identity = new SessionProfile { user_id = otherId,
                    name = viewingClient ? item.client_name : item.therapist_name,
                    avatar_url = viewingClient ? item.client_avatar_url : item.therapist_avatar_url };
                status.gameObject.SetActive(false);
                DrawUserProfile(box, identity, photo, F("Profile details are unavailable.", "暂时无法查看详细资料。"));
            }
            var friends = FriendsClient.Instance;
            friends.EnsureAccount();
            var person = Array.Find(friends.State?.people ?? Array.Empty<FriendPerson>(),
                p => p != null && p.id == otherId && !string.IsNullOrEmpty(p.code));
            string code = person?.code ?? record?.Account?.AccountCode;
            if (backend.ExternalContactsAllowed && Guid.TryParse(code, out var accountCode))
                friends.Request<SessionProfile>("profile/" + accountCode + "/", null, Show, _ => Unavailable());
            else
                backend.Schedules(item.id + "/participant-profile/", null,
                    json => Show(JsonUtility.FromJson<SessionProfile>(json)), _ => Unavailable());
        }

        private void DrawUserProfile(Transform box, SessionProfile profile, (byte[] bytes, bool suppressAccountPhoto) photo,
            string unavailable = null)
        {
            bool isTherapist = profile.user_type == "psychologist";
            var professional = isTherapist ? profile.therapist : null;
            string name = string.IsNullOrWhiteSpace(professional?.display_name) ? profile.name : professional.display_name;
            string role = isTherapist ? F("Therapist", "咨询师") :
                profile.user_type == "client" ? F("Client", "来访者") : F("Participant", "参与者");
            var fields = SessionProfileFields(profile);
            fields.RemoveAll(field => field.Key == "Name" || field.Key == "Professional display name" ||
                field.Key == "Practice name" || field.Key == "Professional title");
            if (fields.Count == 0 && !(professional?.certificates?.Length > 0))
            {
                var card = (RectTransform)box;
                card.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                    Mathf.Min(card.rect.height, unavailable == null ? 260 : 320));
            }
            var content = ClientScroll(box, "Profile details", .04f, .04f, .92f, .76f);
            var hero = ClientRow(content, "Identity", 116);
            var portrait = ClientRect(hero, "Avatar", 0, .5f, 0, 0);
            portrait.pivot = new Vector2(0, .5f);
            portrait.anchoredPosition = new Vector2(12, 0);
            portrait.sizeDelta = new Vector2(66, 66);
            var circle = portrait.gameObject.AddComponent<Image>();
            circle.sprite = SessionAvatars.Circle();
            circle.color = new Color32(31, 85, 84, 255);
            portrait.gameObject.AddComponent<Mask>();
            var initials = ClientText(portrait, string.IsNullOrWhiteSpace(name) ? "?" :
                System.Globalization.StringInfo.GetNextTextElement(name.Trim()), 26, 0, 0, 1, 1, Color.white);
            initials.alignment = TextAlignmentOptions.Center;
            StartCoroutine(SessionAvatars.Photo(portrait, initials, profile, photo));
            TMP_Text HeroLine(string text, int size, float y, float height, Color color)
            {
                var line = ClientText(hero, text, size, 0, y, .98f, height, color);
                line.rectTransform.offsetMin = new Vector2(92, 0);
                return line;
            }
            HeroLine(role, 14, .69f, .23f, HomeMuted);
            HeroLine(name, 24, .33f, .37f, EntryInk).fontStyle = FontStyles.Bold;
            var subtitle = string.Join(" · ", Array.FindAll(new[] { professional?.professional_title, professional?.practice_name },
                value => !string.IsNullOrWhiteSpace(value)));
            if (subtitle.Length > 0) HeroLine(subtitle, 16, .03f, .30f, HomeText);
            if (unavailable != null)
                ClientText(ClientRow(content, "Profile status", 54), unavailable, 15, .03f, 0, .94f, 1, HomeMuted);
            if (!isTherapist) return;
            foreach(var field in fields)
            {
                var row=ClientRow(content,field.Key,80);
                string caption=Localization.Get(field.Key);
                if (field.Key == "About your practice") caption = F("About", "个人简介");
                int hint=caption.IndexOfAny(new[]{'(','（'});
                if(hint>0) caption=caption.Substring(0,hint).Trim();
                var label=ClientText(row,caption,12,.03f,.65f,.94f,.30f,HomeMuted);label.richText=false;
                var value=ClientText(row,field.Value,16,.03f,.04f,.94f,.58f,HomeText);value.richText=false;
                // Measure long text against the actual dialog width; never truncate a bio.
                float width=Mathf.Max(180,((RectTransform)box).rect.width*.82f);
                float height=Mathf.Max(80,value.GetPreferredValues(field.Value,width,0).y+48);
                row.GetComponent<LayoutElement>().preferredHeight=height;
                var valueRT=value.rectTransform;valueRT.anchorMax=new Vector2(.97f,1);valueRT.offsetMax=new Vector2(0,-32);
                var labelRT=label.rectTransform;labelRT.anchorMin=new Vector2(.03f,1);labelRT.anchorMax=new Vector2(.97f,1);labelRT.offsetMin=new Vector2(0,-30);labelRT.offsetMax=Vector2.zero;
            }
            if (professional?.qualifications?.Length > 0 || professional?.certificates?.Length > 0)
                ClientText(ClientRow(content, "Credential status", 60),
                    Localization.Get("Credentials are self-reported and have not been verified."), 14, .03f, 0, .94f, 1, HomeMuted);
            if (professional?.certificates != null)
                foreach (var certificate in professional.certificates)
                    if (certificate != null) CertificateLink(content, certificate);
        }
    }
}
