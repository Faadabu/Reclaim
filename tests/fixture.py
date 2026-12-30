"""Minimal artificial NTFS records for the cross-platform regression suite."""
import struct
import sys
from pathlib import Path
from host import scan, extract

CLUSTER = 4096
MFT = CLUSTER * 4


def put(b, at, value, size):
    b[at:at+size] = value.to_bytes(size, 'little')


def align(n):
    return (n + 7) & ~7


def resident(kind, value):
    a = bytearray(align(24 + len(value)))
    struct.pack_into('<II', a, 0, kind, len(a))
    struct.pack_into('<IH', a, 16, len(value), 24)
    a[24:24 + len(value)] = value
    return a


def nonresident(size, runlist):
    a = bytearray(align(64 + len(runlist)))
    count = (size + CLUSTER-1) // CLUSTER
    struct.pack_into('<IIB', a, 0, 128, len(a), 1)
    struct.pack_into('<QH', a, 24, count-1, 64)
    struct.pack_into('<QQQ', a, 40, count*CLUSTER, size, size)
    a[64:64 + len(runlist)] = runlist
    return a


def record(name, data, active=False):
    b = bytearray(1024)
    struct.pack_into('<4sHH', b, 0, b'FILE', 48, 3)
    f = bytearray(66)
    f[64] = len(name.encode('utf-16le')) // 2
    f[65] = 1
    f.extend(name.encode('utf-16le'))
    attrs = resident(48, f) + data + bytes.fromhex('ffffffff00000000')
    struct.pack_into('<HHII', b, 20, 56, int(active), 56+len(attrs), 1024)
    b[56:56+len(attrs)] = attrs
    b[48:54] = b'AB' + b[510:512] + b[1022:1024]
    b[510:512] = b[1022:1024] = b'AB'
    return b


def fixture():
    b = bytearray(CLUSTER * 128)
    b[3:11] = b'NTFS    '
    put(b, 11, 512, 2)
    b[13] = 8
    put(b, 40, len(b)//512-1, 8)
    put(b, 48, 4, 8)
    b[64] = 246
    b[510:512] = b'\x55\xaa'
    payload = b'number,square\r\n' + b''.join(f'{i},{i*i}\r\n'.encode() for i in range(24000))
    records = [
        record('$MFT', nonresident(4096, bytes([17,1,4,0])), True),
        record('Letter.txt', resident(128, b'You recovered this letter with Reclaim.\r\n')),
        # Two extents. LCN 110 followed by a negative relative delta to LCN 8.
        record('Numbers.csv', nonresident(len(payload), bytes([17,1,110,17,93,154,0]))),
        record('Active.txt', resident(128, b'live'), True)
    ]
    b[MFT:MFT+4096] = b''.join(records)
    b[110*CLUSTER:111*CLUSTER] = payload[:CLUSTER]
    tail = payload[CLUSTER:]
    b[8*CLUSTER:8*CLUSTER+len(tail)] = tail
    return b, payload


if __name__ == '__main__':
    exe = sys.argv[1]
    b, payload = fixture()
    rows = scan(exe, b)
    assert rows == scan(exe, b, bom=True)
    assert [r[1] for r in rows] == ['Letter.txt', 'Numbers.csv']
    assert extract(b, rows[1]) == payload
    prefix = bytes(1048576)
    image = prefix + b
    assert scan(exe, image, 'volumes') == [('V', str(len(prefix)), str(len(b)-512))]
    assert extract(image, scan(exe, image, base=len(prefix))[1]) == payload
    torn = b.copy()
    torn[MFT+1024+510] ^= 1
    assert len(scan(exe, torn)) == 1
    broken = b.copy()
    broken[MFT+510] ^= 1
    scan(exe, broken, expected=5)
    for value in (bytes([17,1,127,0]), bytes([1,1,0,0]), bytes([17,1,255,0])):
        invalid = b.copy()
        i = invalid.index(bytes([17,1,110,17]))
        invalid[i:i+4] = value
        assert len(scan(exe, invalid)) == 1
    b[MFT+1024:MFT+2048] = record('Résumé 🗂.txt', resident(128, bytes(range(256))*2))
    test = scan(exe, b)[0]
    assert test[1] == 'Résumé 🗂.txt' and extract(b, test) == bytes(range(256))*2
    print('Passed multi-run, partition offset, Unicode, fixup and malformed-run tests.')
    if len(sys.argv) == 3:
        with Path(sys.argv[2]).open('xb') as f:
            f.write(fixture()[0])
