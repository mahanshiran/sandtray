"""Record one iOS app process across launches, rotating files without restarting the stream."""
import argparse
from datetime import datetime, timezone
import json
import math
import os
from pathlib import Path
import selectors
import subprocess
import time

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("tool", help="Path to pymobiledevice3")
parser.add_argument("udid")
parser.add_argument("process", help="CFBundleExecutable of the QA app")
parser.add_argument("output", type=Path)
parser.add_argument("--hours", type=float, required=True)
parser.add_argument("--continue-capture", action="store_true", help="Keep existing segments when replacing the collector")
args = parser.parse_args()
if not math.isfinite(args.hours) or args.hours <= 0:
    parser.error("hours must be finite and positive")
os.umask(0o077)
args.output.mkdir(parents=True, exist_ok=args.continue_capture)
end = time.monotonic() + args.hours * 3600
segments = sorted(args.output.glob('iphone-[0-9][0-9][0-9][0-9].log'))
segment = int(segments[-1].stem.split('-')[1]) if segments else 0
timeline_path = args.output / ('collector-'+str(time.time_ns())+'.jsonl' if args.continue_capture else 'collector.jsonl')
with timeline_path.open('x', buffering=1) as timeline:
    def record(event, **fields):
        timeline.write(json.dumps(dict(utc=datetime.now(timezone.utc).isoformat(), event=event, **fields))+'\n')

    def new_segment():
        global segment
        segment += 1
        path = args.output / f'iphone-{segment:04}.log'
        log = path.open('xb', buffering=0)
        record('starting', file=path.name)
        return log

    while time.monotonic() < end:
        log = new_segment()
        with (args.output/'transport.log').open('ab') as errors, selectors.DefaultSelector() as selector:
            proc = subprocess.Popen([args.tool, 'syslog', 'live', '--udid', args.udid,
                                     '--process-name', args.process], stdout=subprocess.PIPE, stderr=errors,
                                    env={**os.environ, 'PYTHONUNBUFFERED':'1', 'NO_COLOR':'1'})
            try:
                selector.register(proc.stdout, selectors.EVENT_READ)
                while time.monotonic() < end:
                    if not selector.select(timeout=1):
                        continue
                    block = os.read(proc.stdout.fileno(), 65536)
                    if not block:
                        record('stream_interrupted', exit_code=proc.wait(), bytes=log.tell())
                        break
                    if log.tell() >= 32*1024*1024:
                        boundary = block.find(b'\n')
                        if boundary >= 0:
                            log.write(block[:boundary+1])
                            record('segment_closed', bytes=log.tell())
                            log.close()
                            log = new_segment()
                            block = block[boundary+1:]
                    log.write(block)
            finally:
                log.close()
                proc.stdout.close()
                if proc.poll() is None:
                    proc.terminate()
                    try:
                        proc.wait(timeout=5)
                    except subprocess.TimeoutExpired:
                        proc.kill()
                        proc.wait()
        time.sleep(min(2, max(0, end-time.monotonic())))
    record('finished')
