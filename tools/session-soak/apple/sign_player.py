"""Sign the separate Unity QA iOS export with the same development identity as its UI runner."""
import argparse
from pathlib import Path
import plistlib
import shutil
import subprocess
import tempfile

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('app',type=Path)
p.add_argument('runner',type=Path)
args=p.parse_args()
bundle='com.mahanshiran.sandtray.physicaltest'
if plistlib.loads((args.app/'Info.plist').read_bytes())['CFBundleIdentifier']!=bundle:
    p.error('Expected the dedicated QA bundle identifier')
with tempfile.TemporaryDirectory() as scratch:
    folder=Path(scratch)
    subprocess.run(['codesign','-d','--extract-certificates',args.runner.resolve()],cwd=folder,check=True)
    import hashlib
    fingerprint=hashlib.sha1((folder/'codesign0').read_bytes()).hexdigest().upper()
    ent=plistlib.loads(subprocess.check_output(['codesign','-d','--entitlements',':-',args.runner],
                                               stderr=subprocess.DEVNULL))
    team=ent['com.apple.developer.team-identifier']
    ent['application-identifier']=team+'.'+bundle
    ent['keychain-access-groups']=[team+'.'+bundle]
    entpath=folder/'entitlements.plist'
    entpath.write_bytes(plistlib.dumps(ent))
    shutil.copy(args.runner/'embedded.mobileprovision',args.app/'embedded.mobileprovision')
    nested=[path for path in args.app.rglob('*') if path.suffix in ('.dylib','.framework','.appex')]
    for path in sorted(nested,key=lambda path:len(path.parts),reverse=True):
        subprocess.run(['codesign','--force','--sign',fingerprint,path],check=True)
    subprocess.run(['codesign','--force','--sign',fingerprint,'--entitlements',entpath,args.app],check=True)
    subprocess.run(['codesign','--verify','--deep','--strict',args.app],check=True)
