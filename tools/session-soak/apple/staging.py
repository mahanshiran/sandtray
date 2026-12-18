"""Check or start the prebuilt, isolated staging server on this Mac."""
import argparse
import json
import os
from pathlib import Path
import signal
import socket
import ssl
import subprocess
import time

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--stage',type=Path,default=Path.home()/'Library/Application Support/SandtrayPhysicalQA')
p.add_argument('--check',action='store_true')
args=p.parse_args()
rt=args.stage/'runtime'
env={**os.environ,**json.loads((rt/'env.json').read_text())}
host=next(v for name,v in ssl._ssl._test_decode_cert(str(rt/'tls.crt'))['subjectAltName']
          if name=='IP Address' and v!='127.0.0.1')
ports=[(host,18771),(host,18772),('127.0.0.1',18773)]
def listening(host,port):
    try:
        with socket.create_connection((host,port),timeout=2):
            return True
    except OSError:
        return False

opened=[listening(*addr) for addr in ports]
if args.check:
    for addr,ready in zip(ports,opened):
        print(f"{addr[0]}:{addr[1]} {'listening' if ready else 'unavailable'}")
    raise SystemExit(0 if all(opened) else 1)
if any(opened):
    p.error('An endpoint is already running. Use --check to see the listeners.')
os.umask(0o077)
base=[str(args.stage/'server-venv/bin/gunicorn'),'sandtray_api.wsgi','--access-logfile',str(rt/'api-access.log'),
      '--error-logfile',str(rt/'api-error.log')]
children=[]
def terminate(signum,frame):
    raise SystemExit(128+signum)
signal.signal(signal.SIGTERM,terminate)
try:
    children.append(subprocess.Popen([*base,'--bind',f'{host}:18771','--workers','2','--keyfile',rt/'tls.key',
                                      '--certfile',rt/'tls.crt'],cwd=args.stage/'backend',env=env))
    children.append(subprocess.Popen([*base,'--bind','127.0.0.1:18773','--workers','1'],
                                     cwd=args.stage/'backend',env=env))
    with (rt/'relay.log').open('a') as relay:
        children.append(subprocess.Popen(['dotnet',args.stage/'relay-local/RelayServer.dll','18772'],stdout=relay,
                                         stderr=relay,env={**env,'RELAY_TLS_CERTIFICATE':str(rt/'relay.pfx'),
                                         'RELAY_REPLAY_STORE':str(rt/'relay-replay.json')}))
        while all(proc.poll() is None for proc in children):
            time.sleep(2)
        raise SystemExit('A staging service exited; see the API and relay logs')
finally:
    for proc in children:
        if proc.poll() is None:
            proc.terminate()
    for proc in children:
        proc.wait(timeout=30)
