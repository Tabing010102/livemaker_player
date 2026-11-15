"""Validate and summarize the independent probe matrix and actual ASF index/header flags."""
from pathlib import Path
import argparse, hashlib, json
from livemaker.archive import LMArchive
from asf_index import inspect, remove_index

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('matrix',type=Path);p.add_argument('native_archive',type=Path);p.add_argument('output',type=Path)
a=p.parse_args();matrix=json.loads((a.matrix/'results.json').read_text(encoding='utf-8-sig'))
headers=[]
for asset in matrix['inputs']:
    path=Path(asset['path']);data=path.read_bytes()
    assert hashlib.sha256(data).hexdigest()==asset['sha256'].lower()
    if path.suffix.lower()!='.wmv':continue
    header={'id':asset['id'],**inspect(data)}
    if asset.get('indexRemoved'):
        assert not header['simpleIndexPresent'] and header['declaredFileBytes']==len(data)
        assert data==remove_index(Path(asset['indexedSource']).read_bytes())
    headers.append(header)
with LMArchive(a.native_archive) as archive:
    original=archive.read('timecode.wmv',skip_checksum=False)
base=next((v for v in matrix['inputs'] if v['id']=='timecode.wmv'),None)
native_hash=hashlib.sha256(original).hexdigest()
if base:assert native_hash==base['sha256'].lower(), 'Probe is not testing the native WMV payload'
runs=matrix['runs'];groups=[]
assert runs and len({(r['id'],r['mode']) for r in runs})==len(runs)
for mode in sorted({r['mode'] for r in runs}):
    group=[r for r in runs if r['mode']==mode]
    assert {r['id'] for r in group}=={v['id'] for v in matrix['inputs']}, 'Incomplete matrix'
    groups.append({'mode':mode,'runs':len(group),'complete':sum(r['complete'] and r['exitCode']==0 and r['videoConnections']>0 for r in group),
                   'timeouts':sum(r['timeout'] for r in group),'minMs':min(r['wallMs'] for r in group),'maxMs':max(r['wallMs'] for r in group)})
report={'machine':'I386','originalLiveMakerExecuted':False,'independentProbeExecuted':True,'nativeWmvSha256':native_hash,'nativePayloadCompared':base is not None,
        'inputs':len(matrix['inputs']),'runs':len(runs),'modes':groups,'asfHeaders':headers,
        'baseWmvGraphs':[r for r in runs if r['id']=='timecode.wmv']}
a.output.write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
print(json.dumps(groups,indent=2))
assert all(r['exitCode']==0 and not r['timeout'] and r['complete'] and r['videoConnections']>0 for r in runs)
assert all(r['rgb24Bytes']>0 for r in runs if r['mode']=='rgb24')
