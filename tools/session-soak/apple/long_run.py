"""Run physical pair trials repeatedly. Each attempt has its own board, logs and outcome."""
import argparse
from datetime import datetime, timezone
import json
import math
import os
from pathlib import Path
import signal
import subprocess
import sys
import time

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--output',type=Path,required=True)
p.add_argument('--hours',type=float,default=8)
p.add_argument('--alternate-mac-quit',action='store_true',help='Alternate abrupt and normal Mac termination')
args, pair_args=p.parse_known_args()
if not math.isfinite(args.hours) or args.hours<=0:
    p.error('hours must be positive')
os.umask(0o077)
args.output.mkdir(parents=True,exist_ok=False)
end=time.monotonic()+args.hours*3600
counts={'passed':0,'completed_with_failures':0,'failed':0}
trial=0
with (args.output/'summary.jsonl').open('x',buffering=1) as summary:
    def event(name,**fields):
        summary.write(json.dumps(dict(utc=datetime.now(timezone.utc).isoformat(),event=name,**fields))+'\n')
    event('started',hours=args.hours)
    while time.monotonic()<end and not (args.output/'STOP').exists():
        trial+=1
        role='therapist' if trial%2 else 'client'
        out=args.output/f'trial-{trial:04}'
        event('trial_started',trial=trial,first_away=role)
        with (args.output/f'trial-{trial:04}-driver.log').open('x') as log:
            cmd=[sys.executable,str(Path(__file__).with_name('physical_pair.py')),*pair_args,'--output',str(out),
                 '--hours','0.0001','--first-away',role]
            if args.alternate_mac_quit:
                cmd.extend(['--mac-quit-mode','abrupt' if trial%2 else 'normal'])
            proc=subprocess.Popen(cmd,stdout=log,stderr=subprocess.STDOUT,start_new_session=True)
            try:
                proc.wait(timeout=1200)
            except subprocess.TimeoutExpired:
                event('trial_timeout',trial=trial)
                os.killpg(proc.pid,signal.SIGTERM)
                try:
                    proc.wait(timeout=15)
                except subprocess.TimeoutExpired:
                    os.killpg(proc.pid,signal.SIGKILL)
                    proc.wait()
        path=out/'timeline.jsonl'
        events=[json.loads(line) for line in path.read_text().splitlines()] if path.exists() else []
        result=events[-1]['event'] if events else 'failed'
        if result not in counts:
            result='failed'
        counts[result]+=1
        event('trial_finished',trial=trial,result=result,counts=counts)
        if result=='failed':
            time.sleep(min(30,max(0,end-time.monotonic())))
    event('finished',trials=trial,counts=counts,operator_stop=(args.output/'STOP').exists())
