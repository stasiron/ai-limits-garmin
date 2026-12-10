# Lists every downloaded Connect IQ watch that supports watch apps + background + glance (CIQ >= 3.1).
import json, os, sys, glob
d = os.path.join(os.environ['APPDATA'], 'Garmin', 'ConnectIQ', 'Devices')
out = []
for f in sorted(glob.glob(os.path.join(d, '*', 'compiler.json'))):
    j = json.load(open(f, encoding='utf8'))
    types = {t['type'] for t in j.get('appTypes', [])}
    if j.get('webDocDeviceGroup') != 'Watches/Wearables': continue
    if not {'watchApp', 'background', 'glance'} <= types: continue
    ver = lambda v: tuple(int(x) for x in v.split('.') if x.isdigit())
    v = max((ver(p.get('connectIQVersion', '0')) for p in j.get('partNumbers', [])), default=(0,))
    if v < (3, 1, 0): continue
    out.append(j['deviceId'])
print(len(out), file=sys.stderr)
print('\n'.join(f'            <iq:product id="{p}"/>' for p in out))
