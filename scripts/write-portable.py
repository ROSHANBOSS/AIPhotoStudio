"""Record every shipped file and write a repeatable Windows portable ZIP."""
import hashlib
import json
from pathlib import Path
import re
import struct
import sys
import uuid
import zipfile


def stable_assembly(path):
    """Canonicalize the legacy .NET compiler's timestamp and generated module ID.

    Only the two first-party, unsigned PE32+ assemblies use this compiler.
    Require its known metadata layout before changing any bytes.
    """
    data = bytearray(path.read_bytes())
    pe = struct.unpack_from('<I', data, 0x3c)[0]
    if data[:2] != b'MZ' or data[pe:pe+4] != b'PE\0\0' or struct.unpack_from('<H', data, pe+24)[0] != 0x20b:
        raise ValueError('Unexpected PE format in '+path.name)
    start = data.index(b'BSJB')
    header = start + 16 + struct.unpack_from('<I', data, start+12)[0]
    count = struct.unpack_from('<H', data, header+2)[0]
    cursor = header + 4
    streams = {}
    for _ in range(count):
        offset, size = struct.unpack_from('<II', data, cursor)
        name_end = data.index(0, cursor+8)
        name = bytes(data[cursor+8:name_end])
        streams[name] = (start+offset, size)
        cursor += 8 + ((name_end-(cursor+8)+4)//4)*4
    guid, guid_size = streams[b'#GUID']
    strings, strings_size = streams[b'#Strings']
    identifier = uuid.UUID(bytes_le=bytes(data[guid:guid+16]))
    tag = b'<PrivateImplementationDetails>{'
    match = re.search(re.escape(tag)+rb'([A-F0-9-]{36})\}\x00', data[strings:strings+strings_size])
    if guid_size != 16 or not match or match[1] != str(identifier).upper().encode('ascii'):
        raise ValueError('Unexpected .NET module identity in '+path.name)
    text = strings+match.start(1)
    data[pe+8:pe+12] = bytes(4)
    data[guid:guid+16] = bytes(16)
    data[text:text+36] = bytes(36)
    content_id = uuid.UUID(bytes=hashlib.sha256(data).digest()[:16], version=4)
    data[guid:guid+16] = content_id.bytes_le
    data[text:text+36] = str(content_id).upper().encode('ascii')
    path.write_bytes(data)


def main():
    app, output = map(Path, sys.argv[1:3])
    for name in ['AIPhotoStudio.exe', 'Raw/CameraRawWorker.exe']:
        stable_assembly(app/name)
    files = sorted(p for p in app.rglob('*') if p.is_file())
    if any(p.suffix.lower() in {'.task','.tflite','.onnx','.sqlite3','.pdb'} for p in files):
        raise ValueError('Unexpected file in portable distribution')
    hashes = {p.relative_to(app).as_posix():hashlib.sha256(p.read_bytes()).hexdigest() for p in files}
    manifest = app/'release.json'
    manifest.write_bytes((json.dumps({'version':sys.argv[3], 'channel':'stable', 'files':hashes}, indent=2)+'\n').encode('utf-8'))
    with zipfile.ZipFile(output, 'x') as z:
        for p in sorted([*files, manifest]):
            info = zipfile.ZipInfo(p.relative_to(app).as_posix(), (2000,1,1,0,0,0))
            info.create_system = 0
            info.external_attr = 0x20
            z.writestr(info, p.read_bytes(), compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
    print(output.name, output.stat().st_size, 'bytes SHA-256', hashlib.sha256(output.read_bytes()).hexdigest())


if __name__ == '__main__':
    main()
