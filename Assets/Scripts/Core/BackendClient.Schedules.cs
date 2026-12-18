using System;
using UnityEngine;
namespace Sandplay.Core
{
    [Serializable] public class ScheduledSession
    {
        public string id,therapist_name,client_name,therapist_avatar_url,client_avatar_url,
            starts_at,status,url,room_code,started_at,ended_at,organization_id,organization_client_id;
        public string kind,server_time,deadline,table_type,test_client_id,timing_mode,ends_at,report_state,report_snapshot_digest;
        public string live_report_id, appointment_id, hosted_session_id;
        [NonSerialized] public string saved_test_report_id;
        public bool auto_submitted,has_submission,submission_late,can_manage,notify_receiver,test_live;
        public int revision,report_revision;
        public float table_width,table_height;
        public int duration_minutes;
        public int therapist_id,client_id,utc_offset_minutes;
    }
    [Serializable] public class ScheduleList
    {
        public ScheduledSession[] items;
        public bool has_more;
        public string state;
        public int ongoing_count;
    }
    [Serializable] public class ScheduleProposal
    {
        public string id,client_code,organization_id,organization_client_id,starts_at;
        public int utc_offset_minutes;
        public int duration_minutes = 60;
    }
    [Serializable] public class ScheduleAction { public string action,room_code; }
    public partial class BackendClient
    {
        public void Schedules(string path,object data,Action<string> done,Action<string> failed)
            => SessionRequest("schedules/" + path, data, done, failed);

        internal void HostedSessions(string id, bool end, Action<string> done, Action<string> failed)
            => SessionRequest("hosted-sessions/" + id + "/", end ? new ScheduleAction { action = "end" } : null, done, failed);

        private void SessionRequest(string path,object data,Action<string> done,Action<string> failed)
        {
            if(!IsLoggedIn){failed?.Invoke("Sign in to view schedules.");return;}
            var guard=CaptureAccountGuard();int epoch=Sandplay.Data.LocalAccountStorage.Epoch;
            bool Current()=>guard() && epoch==Sandplay.Data.LocalAccountStorage.Epoch;
            string url=BaseUrl+"/auth/"+path;
            Action<string> success=value=>{if(Current())done?.Invoke(value);};
            Action<string> error=value=>{if(Current())failed?.Invoke(value);};
            if(data==null)StartCoroutine(Get(url,AccessToken,success,error));
            else StartCoroutine(Post(url,Newtonsoft.Json.JsonConvert.SerializeObject(data,
                new Newtonsoft.Json.JsonSerializerSettings
                {
                    NullValueHandling=Newtonsoft.Json.NullValueHandling.Ignore
                }),AccessToken,success,error));
        }
    }
}
