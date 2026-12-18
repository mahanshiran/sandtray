"""Run a synchronized board test against the physical-test builds on Mac and iPhone."""
import argparse
from datetime import datetime, timezone
import json
import math
import os
import plistlib
import re
from pathlib import Path
import subprocess
import tempfile
import time
import uuid
from player_logs import player_exception

BUNDLE = 'com.mahanshiran.sandtray.physicaltest'
p = argparse.ArgumentParser(description=__doc__)
p.add_argument('--udid', required=True)
p.add_argument('--mac-app', required=True, type=Path)
p.add_argument('--mac-data', required=True, type=Path, help='PhysicalQA directory containing state.json')
p.add_argument('--users', required=True, type=Path)
p.add_argument('--output', type=Path, required=True)
p.add_argument('--phone-logs', type=Path, required=True, help='Active capture_iphone.py output directory')
p.add_argument('--hours', type=float, default=8)
p.add_argument('--host-return',choices=['automatic','room-code'],default='automatic')
p.add_argument('--mac-quit-mode',choices=['normal','abrupt'],default='normal')
p.add_argument('--first-away',choices=['client','therapist'],default='therapist')
p.add_argument('--background-seconds', type=int, default=60)
args = p.parse_args()
if not math.isfinite(args.hours) or args.hours <= 0 or args.background_seconds < 60:
    p.error('Use a positive duration and at least 60 seconds in background')
os.umask(0o077)
args.output.mkdir(parents=True, exist_ok=False)
users = json.loads(args.users.read_text())
timeline = (args.output/'timeline.jsonl').open('x', buffering=1)
domain = ['--domain-type', 'appDataContainer', '--domain-identifier', BUNDLE]
board = 'QA-' + uuid.uuid4().hex[:10]
started = time.monotonic()
mac_process = None
launch_times = {}
player_generations = {}
phone_launch_pids = []
journal_enabled = (args.output.parent/'iphone-journal-enabled').is_file()
degraded = 0
hosted_id = None

def check_capture():
    segments = list(args.phone_logs.glob('iphone-*.log'))
    if not any(path.stat().st_size > 0 and time.time()-path.stat().st_mtime < 120 for path in segments):
        raise RuntimeError('No recent iPhone app log output')
    if not any(path.stat().st_size for path in args.output.glob('mac-*.log')):
        raise RuntimeError('No Mac player log output')

def event(name, **fields):
    timeline.write(json.dumps(dict(utc=datetime.now(timezone.utc).isoformat(),
                                   elapsed=round(time.monotonic()-started,2),event=name,**fields))+'\n')

def device(*cmd):
    return subprocess.run(['xcrun','devicectl','device',*cmd[:2],'--device',args.udid,'--timeout','15',*cmd[2:]],
                          capture_output=True, timeout=20, check=True)

def launch_mac():
    global mac_process
    exe = subprocess.check_output(['/usr/libexec/PlistBuddy','-c','Print :CFBundleExecutable',
                                   str(args.mac_app/'Contents/Info.plist')],text=True).strip()
    log = args.output/f'mac-{time.time_ns()}.log'
    launch_times["therapist"]=time.time()
    mac_process = subprocess.Popen([args.mac_app/'Contents/MacOS'/exe,'-logFile',log],
                                   stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
    event('mac_launch',pid=mac_process.pid,log=log.name)

def read(role):
    if role == 'therapist':
        if mac_process.poll() is not None:
            raise RuntimeError('Mac player exited')
        return json.loads((args.mac_data/'state.json').read_text())
    with tempfile.TemporaryDirectory() as tmp:
        target = Path(tmp)/'state.json'
        device('copy','from',*domain,'--source','Documents/PhysicalQA/state.json','--destination',str(target))
        return json.loads(target.read_text())

def wait(role, label, condition, timeout=90, after=None):
    end = time.monotonic()+timeout
    latest = None
    last_error = ''
    while time.monotonic()<end:
        try:
            latest = read(role)
            stamp = datetime.fromisoformat(latest['utc'].replace('Z','+00:00')).timestamp()
            if abs(time.time()-stamp)<15 and (after is None or stamp>=after) and condition(latest):
                event('observed',role=role,check=label,state=latest)
                return latest
        except (OSError, ValueError, subprocess.SubprocessError) as error:
            last_error = type(error).__name__
        time.sleep(1)
    event('assertion_failed',role=role,check=label,state=latest,transport=last_error)
    raise RuntimeError(f'{role}: {label}')

def command(role, action, **fields):
    request_id = uuid.uuid4().hex
    payload = json.dumps(dict(id=request_id,action=action,**fields))
    event('command',role=role,action=action,id=request_id)
    if role=='therapist':
        temp = args.mac_data/'input.pending'
        temp.write_text(payload)
        temp.replace(args.mac_data/'input.json')
    else:
        with tempfile.TemporaryDirectory() as tmp:
            temp=Path(tmp)/'input.json'
            temp.write_text(payload)
            for attempt in range(3):
                try:
                    device('copy','to',*domain,'--source',str(temp),'--destination','Documents/PhysicalQA/input.json')
                    break
                except (subprocess.CalledProcessError,subprocess.TimeoutExpired) as error:
                    # The app can consume input.json before devicectl finishes checking
                    # the destination. Confirm delivery before retrying the same action ID.
                    diagnostics=(error.stderr or b'').decode('utf-8',errors='replace')
                    error_codes=re.findall(r'(?:[\w.]+Error|[\w.]+ErrorDomain)\s+(?:code\s+)?-?\d+',diagnostics,re.I)
                    event('phone_command_transport_error',id=request_id,attempt=attempt+1,
                          status=getattr(error,'returncode',None),error_codes=error_codes)
                    time.sleep(1)
                    try:
                        if read(role).get('qaLastId')==request_id:
                            break
                    except (OSError,ValueError,subprocess.SubprocessError):
                        pass
                    if attempt==2:
                        raise
    state=wait(role,action+' acknowledged',lambda s:s['qaLastId']==request_id)
    if state['qaOutcome'] not in ('accepted','signed in','placed'):
        raise RuntimeError(f"{role} {action}: {state['qaOutcome']}")

def signed(role):
    previous=player_generations.get(role)
    state=wait(role,'player responding',lambda s:s.get('generation') and s['generation']!=previous,
               after=launch_times[role])
    player_generations[role]=state['generation']
    if not state['signedIn']:
        command(role,'login',**users[role])
    wait(role,'dedicated identity',lambda s:s['signedIn'] and s['account']=='Physical QA '+role)

def host(action):
    global hosted_id
    command('therapist',action,value=board)
    state=wait('therapist','hosting intended board',lambda s:s['online'] and s['host'] and s['room'] and s['boardName']==board)
    if not state['signedIn'] or not state.get('hostedId') or (hosted_id is not None and state['hostedId'] != hosted_id):
        raise RuntimeError('Expected to recover the same hosted session identity')
    hosted_id=state['hostedId']
    return state['room']

def joined(room):
    wait('client','joined same room',lambda s:s['online'] and s['room']==room and s.get('hostedId')==hosted_id and not s['host'])
    wait('therapist','connected peer',lambda s:s['room']==room and s.get('hostedId')==hosted_id and s['peers']==1)

def grant(role):
    command('therapist','grant',value='client' if role=='client' else 'host')
    wait(role,'editing permission',lambda s:s['role']=='Patient')

def position(role, x, item=None, after=None):
    def matches(s):
        pieces=s.get('board') or []
        return s['online'] and len(pieces)==1 and (item is None or item==pieces[0]['item']) and abs(pieces[0]['x']-x)<0.02
    return wait(role,'miniature at '+str(x),matches,after=after)['board'][0]['item']

def phone_lifecycle_log():
    with tempfile.TemporaryDirectory() as tmp:
        target=Path(tmp)/'lifecycle.tsv'
        device('copy','from',*domain,'--source','Documents/PhysicalQA/lifecycle.tsv','--destination',str(target))
        return target.read_bytes()

def archive_phone_logs():
    if not journal_enabled:
        return
    for name in ('current','previous'):
        # Each trial launches a fresh iPhone process, then restarts it once.
        # The local journal retains Unity messages even if the live log stream disconnected.
        with tempfile.TemporaryDirectory() as tmp:
            target=Path(tmp)/'player.log'
            for attempt in range(3):
                try:
                    device('copy','from',*domain,'--source',f'Documents/PhysicalQA/player-{name}.log','--destination',str(target))
                    break
                except subprocess.SubprocessError:
                    if attempt==2:
                        raise
                    time.sleep(1)
            data=target.read_bytes()
            first=re.match(rb'\d+\.\d+\t(\d+)\t',data)
            if not first:
                raise RuntimeError(f'Missing iPhone {name} process log')
            pid=int(first[1])
            if len(phone_launch_pids)>=2 and pid!=phone_launch_pids[-2 if name=='previous' else -1]:
                raise RuntimeError(f'iPhone {name} log came from a different process')
            (args.output/f'iphone-{pid}.log').write_bytes(data)
            event('iphone_log_archived',pid=pid,bytes=len(data),slot=name)

def check_player_exceptions():
    fault=player_exception(args.output)
    if fault:
        name,kind=fault
        raise RuntimeError(f'Player exception in {name}: {kind}')

def phone_log_offsets():
    global journal_enabled
    since=None
    try:
        journal_offset=len(phone_lifecycle_log())
        journal_enabled=True
    except (OSError,subprocess.SubprocessError):
        journal_offset=None
        if journal_enabled:
            # A fresh installation creates the journal on its first pause.
            state=wait('client','device clock before background',lambda s:s.get('focused') is True)
            since=datetime.fromisoformat(state['utc'].replace('Z','+00:00')).timestamp()
            journal_offset=0
    return {path: path.stat().st_size for path in args.phone_logs.glob('iphone-*.log')},journal_offset,since

def confirm_phone_pause(offsets):
    # Use the phone's timestamps for both edges. The Unity callback confirms when the app was backgrounded.
    offsets,journal_offset,since=offsets
    deadline=time.monotonic()+12
    while journal_offset is not None and time.monotonic()<deadline:
        try:
            appended=phone_lifecycle_log()[journal_offset:]
        except (OSError,subprocess.SubprocessError):
            appended=b''
        edges=re.findall(rb'^(\d+\.\d+)\t(\d+)\t(pause|resume)$',appended,re.M)
        if since is not None:
            edges=[e for e in edges if float(e[0])>=since]
        for before,after in zip(edges,edges[1:]):
            if before[1]==after[1] and before[2]==b'pause' and after[2]==b'resume':
                seconds=float(after[0])-float(before[0])
                (args.output/f'iphone-lifecycle-{time.time_ns()}.tsv').write_bytes(appended)
                event('iphone_pause_measured',seconds=round(seconds,6),source='iPhone lifecycle file')
                if seconds+0.25<args.background_seconds:
                    raise RuntimeError('iPhone returned early during its background interval')
                return
        # devicectl may finish launching before Unity has received its resume callback.
        time.sleep(0.4)
    pattern = re.compile(rb'^([0-9-]+ [0-9:.]+).*?UnityFramework.*?\[PhysicalQA\] paused=(True|False)')
    deadline = time.monotonic()+8
    while time.monotonic()<deadline:
        transitions = []
        for path in sorted(args.phone_logs.glob('iphone-*.log')):
            with path.open('rb') as file:
                file.seek(offsets.get(path,0))
                for line in file:
                    match = pattern.match(line)
                    if match:
                        transitions.append((datetime.fromisoformat(match[1].decode()),match[2]))
        for (start, first), (stop, second) in zip(transitions,transitions[1:]):
            if first==b'True' and second==b'False':
                seconds=(stop-start).total_seconds()
                event('iphone_pause_measured',seconds=seconds,source='iPhone live log')
                if seconds+0.25<args.background_seconds:
                    raise RuntimeError('iPhone returned early during its background interval')
                return
        time.sleep(0.5)
    raise RuntimeError('Missing iPhone pause/resume evidence in app log')

def background(role):
    if role=='client':
        device('process','launch','com.apple.mobiletimer')
    else:
        mac_window('activate')
        wait('therapist','Mac active before switching away',lambda s:s.get('focused') is True,timeout=15)
        mac_window('hide')
        wait('therapist','Mac in background',lambda s:s.get('focused') is False,timeout=15,after=time.time()-1)
    event('background_requested',role=role)

def foreground(role):
    if role=='client':
        device('process','launch',BUNDLE)
    else:
        mac_window('activate')
        wait('therapist','Mac active after return',lambda s:s.get('focused') is True,timeout=15,after=time.time()-1)
    event('foreground_requested',role=role)

def mac_window(action):
    subprocess.run(['xcrun','swift',str(Path(__file__).with_name('mac_window.swift')),
                    str(mac_process.pid),action],check=True,timeout=30,capture_output=True)

def quit_player(role):
    if role=='therapist':
        event('mac_quit_requested',mode=args.mac_quit_mode,pid=mac_process.pid)
        if args.mac_quit_mode=='normal':
            mac_window('quit')
        else:
            mac_process.kill()
        mac_process.wait(timeout=25)
        launch_mac()
    else:
        with tempfile.TemporaryDirectory() as tmp:
            result=Path(tmp)/'pid.json'
            device('process','launch','--json-output',str(result),BUNDLE)
            pid=json.loads(result.read_text())['result']['process']['processIdentifier']
            device('process','terminate','--kill','--pid',str(pid))
            event('terminated',role=role,pid=pid)
            launch_times['client']=time.time()
            device('process','launch','--json-output',str(result),BUNDLE)
            new_pid=json.loads(result.read_text())['result']['process']['processIdentifier']
            if new_pid==pid:
                raise RuntimeError('Expected a new iPhone process')
            phone_launch_pids[:]=[pid,new_pid]
            event('cold_launch',role=role,pid=new_pid)

try:
    event('begin',board=board,hours=args.hours)
    mac_build=args.output.parent/'mac-build.json'
    if mac_build.is_file():
        app=Path(json.loads(mac_build.read_text())['app'])
        if plistlib.loads((app/'Contents/Info.plist').read_bytes())['CFBundleIdentifier']!=BUNDLE:
            raise RuntimeError('Mac build must use the dedicated QA bundle')
        args.mac_app=app
        event('qa_mac_build_selected',app=str(app))
    (args.output/'iphone-logs').symlink_to(args.phone_logs.resolve(),target_is_directory=True)
    install = args.output.parent/'install-next.json'
    if install.exists():
        build = json.loads(install.read_text())
        app = Path(build['app'])
        if plistlib.loads((app/'Info.plist').read_bytes())['CFBundleIdentifier'] != BUNDLE:
            raise RuntimeError('Phone build must use the dedicated QA bundle')
        subprocess.run(['xcrun','devicectl','device','install','app','--device',args.udid,
                        '--timeout','150',str(app)],check=True,capture_output=True,timeout=160)
        install.rename(args.output/'installed.json')
        if build.get('journal'):
            (args.output.parent/'iphone-journal-enabled').touch()
            journal_enabled=True
        event('qa_phone_build_installed',app=app.name)
    launch_mac()
    launch_times['client']=time.time()
    device('process','launch','--terminate-existing',BUNDLE)
    time.sleep(3)
    for role in ('therapist','client'):
        signed(role)
    room=host('host')
    command('client','join',value=room)
    joined(room)
    grant('client')
    command('client','place',x=0.25)
    item=position('therapist',0.25)
    position('client',0.25,item)
    cycle=0
    while time.monotonic()-started<args.hours*3600 or cycle==0:
        pairs=[('therapist','client'),('client','therapist')]
        if args.first_away=='client':
            pairs.reverse()
        for away,peer in pairs:
            grant(peer)
            offsets=phone_log_offsets() if away=='client' else None
            background(away)
            away_start=time.monotonic()
            x=-1.0 if away=='client' else 1.0
            command(peer,'move',x=x)
            position(peer,x,item)
            time.sleep(max(0,away_start+args.background_seconds-time.monotonic()))
            away_seconds=time.monotonic()-away_start
            resumed=time.time()
            foreground(away)
            if offsets is not None:
                confirm_phone_pause(offsets)
            check_capture()
            automatic=True
            try:
                wait('therapist','automatic peer recovery',lambda s:s['online'] and s['room']==room and s.get('hostedId')==hosted_id and s['peers']==1,timeout=45,after=resumed)
                wait('client','automatic client recovery',lambda s:s['online'] and s['room']==room and s.get('hostedId')==hosted_id,timeout=15,after=resumed)
                position(away,x,item,after=resumed)
            except RuntimeError:
                degraded+=1
                automatic=False
                event('automatic_reconnect_failed',role=away,cycle=cycle)
                command('client','join',value=room)
                joined(room)
                position(away,x,item)
            check_capture()
            grant(away)
            command(away,'move',x=x/2)
            position(peer,x/2,item)
            event('resume_edits_passed',role=away,automatic=automatic,cycle=cycle,away_seconds=round(away_seconds,2))
            quit_player(away)
            signed(away)
            if away=='therapist':
                room=host('rehost')
            returned_by='existing connection'
            if away=='therapist' and args.host_return=='automatic':
                # The guest is still running. Give its account-bound recovery a chance to
                # discover the replacement room before simulating manual entry.
                try:
                    wait('client','found replacement room automatically',
                         lambda s:s['online'] and s['room']==room and s.get('hostedId')==hosted_id,timeout=45)
                    returned_by='automatic'
                except RuntimeError:
                    degraded+=1
                    event('host_replacement_recovery_failed',cycle=cycle)
                    command('client','join',value=room)
                    returned_by='room code after timeout'
            else:
                current=wait('client','client responsive after restart',lambda s:True)
                if not current['online'] or current['room']!=room:
                    command('client','join',value=room)
                    returned_by='room code'
            joined(room)
            for role in ('therapist','client'):
                position(role,x/2,item)
            grant(away)
            command(away,'move',x=x*0.75)
            position(peer,x*0.75,item)
            grant(peer)
            command(peer,'move',x=x/2)
            position(away,x/2,item)
            event('cold_rejoin_passed',role=away,cycle=cycle,guest_return=returned_by,edits_after_restart=True)
        archive_phone_logs()
        cycle+=1
except Exception as error:
    event('failure_detected',error=str(error))
    # Preserve evidence from incomplete trials without changing their verdict.
    try:
        archive_phone_logs()
    except (OSError,RuntimeError,subprocess.SubprocessError):
        pass
    event('failed',error=str(error))
    raise

finally:
    if mac_process is not None and mac_process.poll() is None:
        mac_process.terminate()
        try:
            mac_process.wait(timeout=15)
        except subprocess.TimeoutExpired:
            mac_process.kill()
            mac_process.wait()

try:
    check_player_exceptions()
except RuntimeError as error:
    event('failed',error=str(error))
    raise
event('completed_with_failures' if degraded else 'passed',cycles=cycle,automatic_recovery_failures=degraded)
