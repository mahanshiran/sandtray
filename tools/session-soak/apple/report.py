"""Render a live Markdown report from the physical pair runner's event files."""
import argparse
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import time
from player_logs import player_exception

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('run',type=Path,help='Directory containing summary.jsonl and trial folders')
p.add_argument('--follow',action='store_true')
args=p.parse_args()

def events(path):
    if not path.is_file():
        return []
    rows=[]
    for line in path.read_text().splitlines():
        try:
            rows.append(json.loads(line))
        except json.JSONDecodeError:
            break
    return rows

def render():
    summary=events(args.run/'summary.jsonl')
    totals={'passed':0,'completed_with_failures':0,'failed':0}
    consecutive=0
    log_failures={}
    for row in summary:
        if row['event']=='trial_finished':
            folder=args.run/f"trial-{row['trial']:04}"
            result=row['result']
            if fault:=player_exception(folder):
                log_failures[folder.name]=fault
                result='failed'
            totals[result]+=1
            consecutive=consecutive+1 if result=='passed' else 0
    finished=bool(summary and summary[-1]['event']=='finished')
    lines=['# Sandtray physical session test', '',
           f"Updated {datetime.now(timezone.utc).strftime('%Y-%m-%d %H:%M:%S')} UTC.", '',
           'Finished.' if finished else 'In progress.', '',
           f"Completed trials — {totals['passed']} passed, {totals['completed_with_failures']} completed with a recovery failure, {totals['failed']} stopped at a failed check.", '',
           f"Consecutive fully passing trials so far: {consecutive}.", '',
           '| Trial | Device | Minute away and bidirectional edit | Quit and rejoin | Player logs |','|---|---|---|---|---|']
    for folder in sorted(args.run.glob('trial-*')):
        if not folder.is_dir():
            continue
        rows=events(folder/'timeline.jsonl')
        mac_quit=next((r['mode'] for r in rows if r['event']=='mac_quit_requested'),None)
        phone_pause=next((r['seconds'] for r in rows if r['event']=='iphone_pause_measured'),None)
        for role,device in [('therapist','Mac'),('client','iPhone')]:
            resume='Pending'
            cold='Pending'
            for row in rows:
                if row.get('role')!=role:
                    continue
                if row['event']=='automatic_reconnect_failed':
                    resume='Automatic recovery failed'
                elif row['event']=='resume_edits_passed':
                    resume='Passed automatically' if row['automatic'] else 'Passed after explicit room-code rejoin'
                    seconds=phone_pause if role=='client' else row.get('away_seconds')
                    if seconds is not None:
                        resume+=f' ({seconds:.2f} s)'
                elif row['event']=='cold_rejoin_passed':
                    cold='Passed'
                    details=[]
                    if role=='therapist' and mac_quit:
                        details.append('force-kill' if mac_quit=='abrupt' else 'normal quit')
                    if row.get('guest_return'):
                        details.append('guest return via '+row['guest_return'])
                    if details:
                        cold+=' ('+', '.join(details)+')'
            failed=[r for r in rows if r['event']=='assertion_failed' and r['role']==role]
            if failed and rows[-1]['event']=='failed' and resume!='Pending' and cold=='Pending':
                cold='Failed: '+failed[-1]['check']
            if rows and rows[-1]['event']=='failed':
                resume='Incomplete' if resume=='Pending' else resume
                cold='Incomplete' if cold=='Pending' else cold
            logs=sorted(folder.glob('mac-*.log' if role=='therapist' else 'iphone-*.log'))
            links=', '.join(f'[Log {i}]({folder.name}/{path.name})' for i,path in enumerate(logs,1))
            if not links and role=='client':
                links=f'[Live stream]({folder.name}/iphone-logs)'
            if (fault:=log_failures.get(folder.name)) and fault[0].startswith('mac-' if role=='therapist' else 'iphone-'):
                links+=f' · [{fault[1]}]({folder.name}/{fault[0]})'
            lines.append(f'| [{folder.name}]({folder.name}/timeline.jsonl) | {device} | {resume} | {cold} | {links} |')
    if (args.run.parent/'reconnect-finding.md').exists():
        lines.extend(['','[iPhone recovery evidence](../reconnect-finding.md)'])
    if (args.run.parent/'host-termination-finding.md').exists():
        lines.extend(['','[Mac termination evidence](../host-termination-finding.md)'])
    pending=args.run/f'REPORT.{os.getpid()}.pending'
    pending.write_text('\n'.join(lines)+'\n')
    pending.replace(args.run/'REPORT.md')
    return finished

os.umask(0o077)
while True:
    if render() or not args.follow:
        break
    time.sleep(30)
