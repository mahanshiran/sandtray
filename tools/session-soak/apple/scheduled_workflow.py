"""Exercise a watched and an unwatched timed assignment on the physical QA iPhone and Mac."""

import argparse
import json
import os
import secrets
import ssl
import subprocess
import tempfile
import time
import uuid
from datetime import datetime, timedelta, timezone
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import Request, urlopen

from player_logs import player_exception

BUNDLE = "com.mahanshiran.sandtray.physicaltest"
p = argparse.ArgumentParser(description=__doc__)
p.add_argument("--stage", type=Path, default=Path.home() / "Library/Application Support/SandtrayPhysicalQA")
p.add_argument("--udid", required=True)
p.add_argument("--output", type=Path, required=True)
p.add_argument("--accounts", type=Path, help="Reuse the synthetic account pair from an earlier trial")
p.add_argument(
    "--therapist-forms",
    action="store_true",
    help="Create accounts, profiles and the batch from the Mac forms",
)
p.add_argument(
    "--existing-trial", type=Path, help="Continue an already scheduled batch using its recorded assignments"
)
p.add_argument(
    "--finish-reports",
    type=Path,
    help="Finish the two reports for an existing batch that reached the unattended timer",
)
p.add_argument("--mac-app", type=Path, help="Path to the staging Mac QA application bundle")
p.add_argument(
    "--background-seconds", type=int, default=60, help="Time in Clock before killing the QA client"
)
args = p.parse_args()
if args.background_seconds < 0:
    p.error("--background-seconds must be nonnegative")
os.umask(0o077)
args.output.mkdir(parents=True, exist_ok=False)
timeline = (args.output / "timeline.jsonl").open("x", buffering=1)
rt = args.stage / "runtime"
cert = rt / "tls.crt"
host = next(
    v
    for k, v in ssl._ssl._test_decode_cert(str(cert))["subjectAltName"]
    if k == "IP Address" and v != "127.0.0.1"
)
tls = ssl.create_default_context(cafile=str(cert))
domain = ["--domain-type", "appDataContainer", "--domain-identifier", BUNDLE]
mac_data = Path.home() / "Library/Application Support/Mahanshiran QA/Sandtray QA/PhysicalQA"
therapist = json.loads((rt / "users.json").read_text())["therapist"]
mac_process = None
phone_pid = None


def event(name, **fields):
    entry = dict(utc=datetime.now(timezone.utc).isoformat(), event=name, **fields)
    timeline.write(json.dumps(entry) + "\n")
    print(name, flush=True)


def api(path, token=None, body=None):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    request = Request(
        f"https://{host}:18771/api/" + path,
        headers=headers,
        data=None if body is None else json.dumps(body).encode(),
    )
    try:
        with urlopen(request, context=tls, timeout=10) as response:
            return json.load(response)
    except HTTPError as exc:
        detail = exc.read().decode()[:350]
        raise RuntimeError(f"{path} returned {exc.code}: {detail}") from None


def token_for(identity):
    return api("auth/login/", body={"email": identity["login"], "password": identity["password"]})["access"]


def device(group, action, *options):
    return subprocess.run(
        ["xcrun", "devicectl", "device", group, action, "--device", args.udid, "--timeout", "15", *options],
        capture_output=True,
        timeout=22,
        check=True,
    )


def phone_copy(direction, src, dst):
    device("copy", direction, *domain, "--source", str(src), "--destination", str(dst))


def archive_phone():
    if phone_pid:
        path = args.output / f"iphone-{phone_pid}.log"
        for retry in range(3):
            try:
                phone_copy("from", "Documents/PhysicalQA/player-current.log", path)
                if f"\t{phone_pid}\t" not in path.read_text(errors="replace"):
                    raise OSError("iPhone log does not contain the expected process ID")
                return
            except (OSError, subprocess.SubprocessError):
                if retry == 2:
                    raise
                time.sleep(1)


def start_phone(cold=False):
    global phone_pid
    if cold:
        archive_phone()
        device("process", "terminate", "--kill", "--pid", str(phone_pid))
        event("iPhone process killed", pid=phone_pid)
    with tempfile.TemporaryDirectory() as tmp:
        result = Path(tmp) / "launch.json"
        device(
            "process",
            "launch",
            "--json-output",
            str(result),
            *(() if cold else ("--terminate-existing",)),
            BUNDLE,
        )
        actual = json.loads(result.read_text())["result"]["process"]["processIdentifier"]
    if cold and actual == phone_pid:
        raise RuntimeError("Expected a new iPhone PID")
    phone_pid = actual
    event("iPhone launched", pid=actual)


def start_mac():
    global mac_process
    try:
        previous = read("mac")["generation"]
    except (OSError, ValueError, KeyError):
        previous = None
    if mac_process is not None and mac_process.poll() is None:
        mac_process.terminate()
        mac_process.wait(timeout=15)
    bundle = args.mac_app or args.stage / "scheduled-list" / "Sandtray QA.app"
    app = bundle / "Contents/MacOS/Sandtray QA"
    mac_process = subprocess.Popen(
        [app, "-logFile", args.output / f"mac-{time.time_ns()}.log"],
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    )
    event("Mac launched", pid=mac_process.pid)
    observed("mac", "fresh Mac process ready", lambda s: s["generation"] != previous)


def read(role):
    if role == "mac":
        return json.loads((mac_data / "state.json").read_text())
    with tempfile.TemporaryDirectory() as tmp:
        out = Path(tmp) / "state"
        phone_copy("from", "Documents/PhysicalQA/state.json", out)
        return json.loads(out.read_text())


def until(label, fetch, condition, timeout=60, interval=1):
    deadline = time.monotonic() + timeout
    value = None
    while time.monotonic() < deadline:
        try:
            value = fetch()
        except (OSError, ValueError, subprocess.SubprocessError):
            time.sleep(interval)
            continue
        if condition(value):
            return value
        time.sleep(interval)
    if isinstance(value, dict) and "generation" in value:
        event("last device state", check=label, state=value)
    raise RuntimeError("Timed out waiting for " + label)


def observed(role, label, predicate, timeout=60):
    state = until(
        label,
        lambda: read(role),
        lambda s: (
            abs(time.time() - datetime.fromisoformat(s["utc"].replace("Z", "+00:00")).timestamp()) < 10
            and predicate(s)
        ),
        timeout,
    )
    event(label, role=role, state=state)
    return state


def command(role, action, *, expected_user_id=None, **fields):
    key = uuid.uuid4().hex
    data = json.dumps(dict(id=key, action=action, **fields))
    if role == "mac":
        tmp = mac_data / "scheduled-input.tmp"
        tmp.write_text(data)
        tmp.replace(mac_data / "input.json")
    else:
        with tempfile.TemporaryDirectory() as tmp:
            src = Path(tmp) / "input.json"
            src.write_text(data)
            for attempt in range(3):
                try:
                    phone_copy("to", src, "Documents/PhysicalQA/input.json")
                    break
                except subprocess.SubprocessError:
                    if read(role).get("qaLastId") == key:
                        break
                    if attempt == 2:
                        raise

    # Signing out can rebuild the scene and its observer before the next device poll.
    def completed(state):
        if expected_user_id is not None and state["signedIn"] and state["userId"] == expected_user_id:
            return True
        return state.get("qaLastId") == key or (
            action == "logout" and not state["signedIn"] and state["userId"] == 0
        )

    state = observed(role, action + " acknowledged", completed)
    if action == "logout" and not state["signedIn"] and state["userId"] == 0:
        return state
    if expected_user_id is not None and state["signedIn"] and state["userId"] == expected_user_id:
        return state
    if state["qaOutcome"] not in ("accepted", "placed", "signed in"):
        raise RuntimeError(f"{role} {action}: {state['qaOutcome']}")
    return state


def login(role, identity, expected):
    state = observed(role, "player ready", lambda s: "runningTest" in s)
    if state["signedIn"] and state["userId"] != expected:
        command(role, "logout")
        observed(role, "signed out", lambda s: not s["signedIn"] and not s["userId"])
    if not state["signedIn"] or state["userId"] != expected:
        command(
            role, "login", login=identity["login"], password=identity["password"], expected_user_id=expected
        )
    observed(role, "signed in to intended account", lambda s: s["signedIn"] and s["userId"] == expected)


def setup_accounts(auth):
    if args.accounts:
        return json.loads(args.accounts.read_text())
    clients = []
    for case in ("watched", "unwatched"):
        tag = uuid.uuid4().hex[:10]
        login_name = f"qa-{tag}"
        password = secrets.token_urlsafe(22)
        if args.therapist_forms:
            command("mac", "newProfile")
            form = observed(
                "mac",
                "client setup opened",
                lambda s: (
                    "ClientUsername" in (s.get("formFields") or [])
                    or any(
                        k in (s.get("formButtons") or [])
                        for k in ("Start an empty private library", "新建空白私有资料库")
                    )
                ),
            )
            if "ClientUsername" not in (form.get("formFields") or []):
                command("mac", "setupLibrary")
                observed(
                    "mac", "private QA library opened", lambda s: s["signedIn"] and not s.get("formButtons")
                )
                command("mac", "newProfile")
                observed(
                    "mac",
                    "new account form opened",
                    lambda s: "ClientUsername" in (s.get("formFields") or []),
                )
            command("mac", "newAccount", login=login_name, password=password)
            observed(
                "mac",
                "new account opened its profile form",
                lambda s: "clients.name" in (s.get("formFields") or []),
            )
            contact = login_name + "@example.test"
            command("mac", "finishProfile", value="QA " + tag, login=contact)
            observed(
                "mac", "client profile saved", lambda s: "clients.name" not in (s.get("formFields") or [])
            )
            identity = {"login": login_name, "password": password, "contact": contact}
            identity["token"] = token_for(identity)
            identity["uid"] = api("auth/me/", identity["token"])["id"]
            clients.append(identity)
            event("therapist created account and profile on Mac", case=case, uid=identity["uid"])
            continue
        account = api("auth/clients/new-account/", auth, {"username": login_name, "password": password})
        record = {
            "Id": tag,
            "Name": "QA " + case,
            "Email": login_name + "@example.test",
            "Account": {"UserId": account["id"], "DisplayName": login_name},
            "ReportReceiver": {"ClientSelf": True},
        }
        api(
            "cloud/v1/personal-clients/",
            auth,
            {
                "id": tag,
                "revision": 0,
                "deleted": False,
                "record_json": json.dumps(record),
                "photo_base64": "",
            },
        )
        clients.append({"login": login_name, "password": password, "uid": account["id"], "profile": tag})
        event("therapist created account and linked profile", case=case, uid=account["id"], profile=tag)
    private_accounts = [{k: v for k, v in c.items() if k != "token"} for c in clients]
    (args.output / "private-qa-accounts.json").write_text(json.dumps(private_accounts))
    return clients


def schedule(auth, clients):
    if args.therapist_forms:
        command("mac", "newSchedule")
        observed("mac", "schedule form opened", lambda s: "−" in (s.get("formButtons") or []))
        command("mac", "scheduleProfiles", value=",".join(c["contact"] for c in clients))
        ids = {c["uid"] for c in clients}
        listing = until(
            "both upcoming sessions",
            lambda: api("auth/schedules/?state=upcoming", auth),
            lambda data: ids.issubset({i["client_id"] for i in data["items"]}),
        )
        starts = set()
        for c in clients:
            row = next(i for i in listing["items"] if i["client_id"] == c["uid"])
            c.update(assignment=row["id"], profile=row["test_client_id"])
            assert row["duration_minutes"] == 5
            starts.add(row["starts_at"])
        assert len(starts) == 1
        start = datetime.fromisoformat(starts.pop().replace("Z", "+00:00"))
        event(
            "Mac scheduled both clients", items=[c["assignment"] for c in clients], starts=start.isoformat()
        )
        return start
    start = datetime.now(timezone.utc) + timedelta(seconds=68)
    response = api(
        "auth/schedules/tests/",
        auth,
        {
            "id": str(uuid.uuid4()),
            "client_ids": [c["profile"] for c in clients],
            "starts_at": start.isoformat(),
            "duration_minutes": 5,
            "utc_offset_minutes": 480,
        },
    )
    assert len(response["items"]) == len(clients)
    for c in clients:
        c["assignment"] = next(
            item["id"]
            for item in response["items"]
            if item["test_client_id"] == c["profile"] and item["client_id"] == c["uid"]
        )
    event(
        "one batch assigned distinct sessions",
        items=[c["assignment"] for c in clients],
        starts=start.isoformat(),
        duration_minutes=5,
    )
    return start


def enter(c, upcoming, other=None):
    key = c["assignment"]
    command("phone", "schedules", x=0 if upcoming else 1)
    listed = observed("phone", "assignment visible on schedule", lambda s: key in s["schedules"])
    if other:
        assert other["assignment"] not in listed["schedules"]
    command("phone", "prepare", value=key)
    return observed("phone", "scheduled board opened", lambda s: s["runningTest"] == key and s["ready"], 235)


def at_position(state, x):
    pieces = state.get("board") or []
    return len(pieces) == 1 and abs(pieces[0]["x"] - x) < 0.02


def snapshot_position(raw, x):
    if not raw:
        return False
    pieces = json.loads(raw).get("PlacedObjects") or []
    return len(pieces) == 1 and abs(pieces[0]["Position"]["x"] - x) < 0.02


def recent_cloud_move(result):
    raw = result.get("snapshot")
    if not snapshot_position(raw, 0.8):
        return False
    stamp = datetime.fromisoformat(json.loads(raw)["ModifiedAt"].replace("Z", "+00:00"))
    return abs(time.time() - stamp.timestamp()) < 4.5


def attempt(c):
    return "auth/schedules/tests/" + c["assignment"] + "/attempt/"


def place(x):
    command("phone", "place", x=x)
    return observed("phone", "miniature placed", lambda s: at_position(s, x))


def phone_board_location(assignment):
    with tempfile.TemporaryDirectory() as tmp:
        player = Path(tmp) / "unity.log"
        phone_copy("from", "Documents/PhysicalQA/player-current.log", player)
        name = "Test_" + assignment + ".json"
        location = next(
            (
                s.split("/Documents/", 1)[1]
                for s in reversed(player.read_text(errors="replace").splitlines())
                if "Session saved:" in s and "/Documents/" in s and s.endswith("/" + name)
            ),
            None,
        )
        return "Documents/" + location if location else ""


def saved_phone_board(location):
    with tempfile.TemporaryDirectory() as tmp:
        board = Path(tmp) / "board.json"
        phone_copy("from", location, board)
        return board.read_text(encoding="utf-8-sig")


def move(x):
    command("phone", "move", x=x)
    return observed("phone", "miniature moved", lambda s: at_position(s, x))


def pending(c, x, auth, timeout, *, expired):
    key = c["assignment"]
    until(
        "pending report",
        lambda: api("auth/schedules/reports/?state=pending", auth),
        lambda result: any(row["id"] == key for row in result["items"]),
        timeout,
        3,
    )
    result = api(attempt(c), auth)
    assert (
        result["submission_received"]
        and result["report_state"] == "pending"
        and snapshot_position(result["snapshot"], x)
    )
    notices = api("community/notifications/", auth)["schedule_notifications"]
    assert any(n["schedule_id"] == key and n["event"] == "report_pending" for n in notices)
    item = api("auth/schedules/" + key + "/", auth)
    ended = datetime.fromisoformat(item["ended_at"])
    deadline = datetime.fromisoformat(item["deadline"])
    assert ended == deadline if expired else ended < deadline
    event(
        "pending report matched final miniature",
        assignment=key,
        x=x,
        ended=ended.isoformat(),
        deadline=deadline.isoformat(),
        expired=expired,
    )


def open_pending_editor(client_name, x):
    start_mac()
    observed("mac", "therapist ready to review", lambda s: s["signedIn"] and not s["watching"])
    command("mac", "reportList", x=0)
    observed(
        "mac",
        "client visible in Pending",
        lambda s: not s["showingDone"] and client_name in (s.get("reportRows") or []),
    )
    command("mac", "openReport", value=client_name)
    observed(
        "mac",
        "report editor opened on submitted board",
        lambda s: s["reportEditor"] and at_position(s, x),
        90,
    )


def author_report(c, auth, x, *, recover_draft=False):
    key = c["assignment"]
    client_name = api("auth/schedules/" + key + "/", auth)["client_name"]
    open_pending_editor(client_name, x)
    note = f"QA observation {c['profile']} miniature position {x} ({uuid.uuid4().hex[:8]})"
    command("mac", "writeReport", value=note)
    if recover_draft:

        def written_draft():
            for path in (mac_data.parent / "LocalOwnershipV1" / "accounts").glob("*/*/ReportDrafts/*.json"):
                draft = json.loads(path.read_text(encoding="utf-8-sig"))
                if note in (draft.get("Report", {}).get("Sections", {}).get("Observations") or ""):
                    return draft
            return None

        draft = until("therapist draft on disk", written_draft, bool, 20)
        (args.output / "pre-crash-report-draft.json").write_text(json.dumps(draft))
        pid = mac_process.pid
        mac_process.kill()
        mac_process.wait(timeout=15)
        event("Mac process killed with unsaved report text", pid=pid)
        open_pending_editor(client_name, x)
    command("mac", "saveReport")
    until(
        "report in Done",
        lambda: api("auth/schedules/reports/?state=done", auth),
        lambda result: any(row["id"] == key for row in result["items"]),
        50,
        2,
    )
    saved = json.loads(api(attempt(c), auth)["therapist_report"])
    assert note in saved["ResultText"] and saved["Source"] == "manual"
    assert saved["AuthorUserId"] == api("auth/me/", auth)["id"]
    assert not any(i["id"] == key for i in api("auth/schedules/reports/?state=pending", auth)["items"])
    start_mac()
    command("mac", "reportList", x=1)
    observed(
        "mac",
        "client visible in Done",
        lambda s: s["showingDone"] and client_name in (s.get("reportRows") or []),
    )
    event(
        "authored report persisted and moved from Pending to Done",
        assignment=key,
        author=saved["AuthorUserId"],
    )


def run():
    auth = token_for(therapist)
    therapist_id = api("auth/me/", auth)["id"]
    start_mac()
    if args.finish_reports:
        login("mac", therapist, therapist_id)
        events = [
            json.loads(line) for line in (args.finish_reports / "timeline.jsonl").read_text().splitlines()
        ]
        batch = next(row for row in events if row["event"] == "Mac scheduled both clients")
        assert any(row["event"] == "unwatched assignment left to expire" for row in events)
        for index, key in enumerate(batch["items"]):
            item = api("auth/schedules/" + key + "/", auth)
            client = {"assignment": key, "profile": item["test_client_id"]}
            x = (-0.55, -0.9)[index]
            timeout = max(45, datetime.fromisoformat(item["deadline"]).timestamp() - time.time() + 45)
            pending(client, x, auth, timeout, expired=index == 1)
            author_report(client, auth, x, recover_draft=index == 0)
        return
    start_phone()
    login("mac", therapist, therapist_id)
    a, b = setup_accounts(auth)
    for c in (a, b):
        if "token" not in c:
            c["token"] = token_for(c)
    login("phone", a, a["uid"])
    if args.existing_trial:
        rows = [
            json.loads(line) for line in (args.existing_trial / "timeline.jsonl").read_text().splitlines()
        ]
        batch = next(
            row
            for row in rows
            if row["event"] in ("Mac scheduled both clients", "one batch assigned distinct sessions")
        )
        start = datetime.fromisoformat(batch["starts"])
        for c, key in zip((a, b), batch["items"]):
            row = api("auth/schedules/" + key + "/", auth)
            assert row["client_id"] == c["uid"]
            c.update(assignment=key, profile=row["test_client_id"])
        waiting = next((row for row in reversed(rows) if row["event"] == "prepare acknowledged"), None)
        phone = read("phone")
        if (
            waiting
            and waiting["state"]["generation"] == phone["generation"]
            and datetime.now(timezone.utc) < start
        ):
            observed(
                "phone",
                "scheduled board opened",
                lambda s: s["runningTest"] == a["assignment"] and s["ready"],
                235,
            )
        elif phone["runningTest"] != a["assignment"]:
            enter(a, datetime.now(timezone.utc) < start)
        else:
            observed(
                "phone",
                "scheduled board opened",
                lambda s: s["runningTest"] == a["assignment"] and s["ready"],
            )
    else:
        start = schedule(auth, [a, b])
        for c, other in ((a, b), (b, a)):
            rows = api("auth/schedules/?state=upcoming", c["token"])["items"]
            assert any(row["id"] == c["assignment"] for row in rows) and not any(
                row["id"] == other["assignment"] for row in rows
            )
            waiting = api(attempt(c), c["token"], {"action": "enter"})
            assert waiting["phase"] == "waiting"
        event("each client saw only their own assignment and entered waiting phase")
        enter(a, True, b)
    placed = place(0.35)
    until(
        "live availability",
        lambda: api("auth/schedules/" + a["assignment"] + "/", auth),
        lambda item: item.get("test_live"),
        40,
    )
    command("mac", "watch", value=a["assignment"])
    observed("mac", "therapist saw live miniature", lambda s: s["watching"] and at_position(s, 0.35))
    move(0.8)
    observed("mac", "therapist saw live edit", lambda s: at_position(s, 0.8))
    location = until("path of active iPhone board", lambda: phone_board_location(a["assignment"]), bool, 40)
    until(
        "acknowledged autosave",
        lambda: api(attempt(a), a["token"], {"action": "enter"}),
        recent_cloud_move,
        45,
        0.4,
    )
    event("autosave confirmed before crash", x=0.8)
    command("phone", "move", x=0.95)
    device("process", "launch", "com.apple.mobiletimer")
    backgrounded = time.monotonic()
    latest = until(
        "phone background autosave on disk",
        lambda: saved_phone_board(location),
        lambda raw: snapshot_position(raw, 0.95),
        45,
        0.4,
    )
    time.sleep(max(0, args.background_seconds - (time.monotonic() - backgrounded)))
    event("iPhone stayed in background before crash", seconds=round(time.monotonic() - backgrounded, 2))
    cloud = api(attempt(a), a["token"], {"action": "enter"})["snapshot"]
    if not snapshot_position(cloud, 0.8):
        raise RuntimeError("The upload completed before the local-only checkpoint could be tested")
    (args.output / "pre-crash-local.json").write_text(latest)
    (args.output / "pre-crash-cloud.json").write_text(cloud)
    event("newer background autosave verified on phone", local_x=0.95, server_x=0.8)
    start_phone(cold=True)
    observed(
        "phone",
        "new process after crash",
        lambda s: s["generation"] != placed["generation"] and s["userId"] == a["uid"],
    )
    enter(a, False, b)
    observed(
        "phone",
        "restored exact miniature after crash",
        lambda s: at_position(s, 0.95) and s["board"][0]["item"] == placed["board"][0]["item"],
    )
    move(-0.55)
    command("phone", "submit", value=a["assignment"])
    pending(a, -0.55, auth, 45, expired=False)
    start_mac()
    login("phone", b, b["uid"])
    enter(b, False, a)
    place(0.22)
    move(-0.9)
    event("unwatched assignment left to expire", assignment=b["assignment"])
    author_report(a, auth, -0.55, recover_draft=True)
    pending(
        b,
        -0.9,
        auth,
        max(60, (start + timedelta(minutes=5, seconds=45) - datetime.now(timezone.utc)).total_seconds()),
        expired=True,
    )
    assert datetime.now(timezone.utc) >= start + timedelta(minutes=5)
    author_report(b, auth, -0.9)


try:
    run()
except Exception as error:
    event("workflow failed", error=str(error))
    raise
finally:
    try:
        archive_phone()
    except (OSError, subprocess.SubprocessError):
        event("workflow failed", error="Final iPhone process log unavailable")
        raise
    finally:
        if mac_process is not None and mac_process.poll() is None:
            mac_process.terminate()
            mac_process.wait(timeout=15)
if fault := player_exception(args.output):
    event("workflow failed", file=fault[0], kind=fault[1])
    raise RuntimeError(str(fault))
event("report checks passed" if args.finish_reports else "workflow passed")
