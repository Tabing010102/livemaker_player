"""Read-only PE/Capstone evidence for the sample live.dll; never load or execute it."""
from pathlib import Path
import argparse, hashlib, json, uuid
import pefile
from capstone import Cs, CS_ARCH_X86, CS_MODE_32

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('dll',type=Path);p.add_argument('output',type=Path)
a=p.parse_args();data=a.dll.read_bytes();pe=pefile.PE(data=data);base=pe.OPTIONAL_HEADER.ImageBase
assert hashlib.sha256(data).hexdigest()=='19167dc6cef4f5175eea41bf28bcd7b9d91541dcba3eb4032dd82234baf443d8', 'Address map requires the investigated sample DLL'
assert pe.FILE_HEADER.Machine==0x14c and base==0x10000000
a.output.mkdir(parents=True,exist_ok=True)
def raw(va,size):return pe.get_data(va-base,size)
imports={base+i.address-pe.OPTIONAL_HEADER.ImageBase:(i.name or b'ordinal').decode('ascii') for d in pe.DIRECTORY_ENTRY_IMPORT for i in d.imports}
guid_values={hex(va):str(uuid.UUID(bytes_le=raw(va,16))) for va in list(range(0x1003e0e0,0x1003e390,16))+[0x10042588,0x1003def0]}
strings={hex(va):raw(va,100).split(b'\0')[0].decode('ascii',errors='replace') for va in range(0x10042850,0x10042870,4)}
meta={'dll':str(a.dll),'sha256':hashlib.sha256(data).hexdigest(),'imagebase':hex(base),'guids':guid_values,'extensionStrings':strings,'nativeExecuted':False}
(a.output/'metadata.json').write_text(json.dumps(meta,indent=2),encoding='utf-8')
cs=Cs(CS_ARCH_X86,CS_MODE_32)
ranges=[(0x10002070,0x100020a0),(0x10005ac0,0x10005bb0),(0x10005d00,0x10005ed0),
        (0x100060a0,0x10006210),(0x10006210,0x100067a0),(0x100075c0,0x10007c00),
        (0x100013c0,0x10001e80),(0x10012c80,0x10012f00),(0x10037040,0x10037250)]
lines=[]
for begin,end in ranges:
    lines.append(f'\n# VA {begin:08x}..{end:08x}')
    for i in cs.disasm(raw(begin,end-begin),begin):
        annotation=''
        for address,name in imports.items():
            if hex(address) in i.op_str:annotation=' ; '+name;break
        lines.append(f'{i.address:08x} {i.bytes.hex():24} {i.mnemonic} {i.op_str}{annotation}')
(a.output/'live-video.asm.txt').write_text('\n'.join(lines),encoding='utf-8')
print(json.dumps({'sha256':meta['sha256'],'extensionStrings':strings,'guids':{k:v for k,v in guid_values.items() if int(k,16)>=0x1003e2e0}},indent=2))
