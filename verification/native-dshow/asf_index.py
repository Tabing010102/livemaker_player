"""Inspect ASF headers; create an index-free control without re-encoding media packets."""
from pathlib import Path
import argparse, json, struct, uuid

HEADER = uuid.UUID('75b22630-668e-11cf-a6d9-00aa0062ce6c').bytes_le
FILE_PROPERTIES = uuid.UUID('8cabdca1-a947-11cf-8ee4-00c00c205365').bytes_le
SIMPLE_INDEX = uuid.UUID('33000890-e5b1-11cf-89f4-00a0c90349cb').bytes_le

def properties_offset(data):
    assert data[:16] == HEADER, 'Expected plain ASF, not an MMS transport wrapper'
    header_size = struct.unpack_from('<Q', data, 16)[0]
    count = struct.unpack_from('<I', data, 24)[0]
    pos = 30
    for _ in range(count):
        size = struct.unpack_from('<Q', data, pos + 16)[0]
        assert size >= 24 and pos + size <= header_size
        if data[pos:pos + 16] == FILE_PROPERTIES:
            assert size >= 104
            return pos
        pos += size
    raise AssertionError('Missing ASF File Properties object')

def index_offset(data):
    # FFmpeg also appends this object to nonseekable output, whose Data Object size
    # remains 50. Validate the tail object's length rather than walking that size.
    pos = data.rfind(SIMPLE_INDEX)
    return pos if pos >= 0 and pos + 24 <= len(data) and struct.unpack_from('<Q', data, pos + 16)[0] == len(data) - pos else None

def inspect(data):
    pos = properties_offset(data)
    flags = struct.unpack_from('<I', data, pos + 88)[0]
    return {'bytes': len(data), 'filePropertiesFlags': flags,
            'seekableFlag': bool(flags & 2), 'broadcastFlag': bool(flags & 1),
            'declaredFileBytes': struct.unpack_from('<Q', data, pos + 40)[0],
            'simpleIndexPresent': index_offset(data) is not None}

def remove_index(data):
    pos = properties_offset(data)
    index = index_offset(data)
    assert index is not None and not inspect(data)['broadcastFlag']
    output = bytearray(data[:index])
    struct.pack_into('<Q', output, pos + 40, len(output))
    assert not inspect(output)['simpleIndexPresent']
    return output

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source', type=Path)
    parser.add_argument('destination', type=Path)
    args = parser.parse_args()
    args.destination.write_bytes(remove_index(args.source.read_bytes()))
    print(json.dumps(inspect(args.destination.read_bytes())))
