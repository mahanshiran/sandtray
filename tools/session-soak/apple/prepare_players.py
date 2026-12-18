"""Prepare a disposable git archive of Sandtray for a pinned local staging service."""
import argparse
import hashlib
import ipaddress
from pathlib import Path
import re
import shutil
import ssl

p = argparse.ArgumentParser()
p.add_argument('project', type=Path)
p.add_argument('address', type=ipaddress.IPv4Address)
p.add_argument('certificate', type=Path)
args = p.parse_args()
project = args.project.resolve()
if (project / '.git').exists() or project == Path(__file__).resolve().parents[3]:
    p.error('Use a disposable git archive for modified staging code')
core = project / 'Assets/Scripts/Core'
editor = project / 'Assets/Editor'
templates = Path(__file__).parent
def change(file, old, new):
    data = file.read_text()
    if data.count(old) != 1:
        raise ValueError(f'Expected one occurrence in {file}')
    file.write_text(data.replace(old, new))

change(project/'Assets/Plugins/iOS/SandtraySecureStore.mm', '@"com.mahanshiran.sandtray.auth"', '@"com.mahanshiran.sandtray.physicaltest.auth"')
change(core/'SecureCredentialStore.cs', '"com.mahanshiran.sandtray.auth"', '"com.mahanshiran.sandtray.physicaltest.auth"')
change(core/'AccountRegion.cs','region == Hangzhou ? "sandtray-api.mahanshiran.com" : "api.sandtraypro.com"',f'"{args.address}"')
change(core/'AccountRegion.cs','HostFor(region) + "/api"','HostFor(region) + ":18771/api"')
change(core/'NetworkBootstrapper.cs','const int Port = 7777','const int Port = 18772')
change(core/'NetworkBootstrapper.Authentication.cs','new SslStream(stream, false)','new SslStream(stream, false, (sender, cert, chain, errors) => address == PhysicalQATrust.Host && cert != null && PhysicalQATrust.Matches(cert.GetRawCertData()))')
for script in (project/'Assets/Scripts').rglob('*.cs'):
    old = script.read_text()
    new = re.sub(r'\b(req|request)\.SendWebRequest\(\)', r'Sandplay.Core.PhysicalQATrust.Send(\1)', old)
    if new != old:
        script.write_text(new)
pin = hashlib.sha256(ssl.PEM_cert_to_DER_cert(args.certificate.read_text())).hexdigest().upper()
(core/'PhysicalQATrust.cs').write_text('''
using System;
using System.Security.Cryptography;
using UnityEngine.Networking;
namespace Sandplay.Core {
    internal sealed class PhysicalQATrust : CertificateHandler {
        internal const string Host = "HOST";
        internal static bool Matches(byte[] der) {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(der)).Replace("-", "") == "PIN";
        }
        protected override bool ValidateCertificate(byte[] cert) => Matches(cert);
        internal static UnityWebRequestAsyncOperation Send(UnityWebRequest req) {
            var uri = req.uri;
            if (uri != null && uri.Scheme == "https" && uri.Host == Host && uri.Port == 18771)
                req.certificateHandler = new PhysicalQATrust();
            return req.SendWebRequest();
        }
    }
}
'''.replace('HOST',str(args.address)).replace('PIN',pin))
shutil.copyfile(templates/'PhoneLog.mm.txt', project/'Assets/Plugins/iOS/PhysicalQALog.mm')
shutil.copyfile(templates/'BoardProbe.cs.txt', core/'PhysicalQAClock.cs')
shutil.copyfile(templates/'PhysicalBuild.cs.txt', editor/'PhysicalBuild.cs')
for file in ('SandtrayPushPostBuild.cs', 'SandtrayScheduleLinksBuild.cs'):
    (editor/file).unlink()
