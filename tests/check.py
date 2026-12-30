import base64
import io
import sys
import zipfile
from host import extract, scan

exe = sys.argv[1]
png = base64.b64decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=')
pdf = b'%PDF-1.4\n1 0 obj\n<<>>\nendobj\n%%EOF'
jpg = b'\xff\xd8\xff\xe0' + bytes(64) + b'\xff\xd9'
archive = io.BytesIO()
with zipfile.ZipFile(archive, 'w') as z:
    z.writestr('one.txt', b'hello')
    z.writestr('two.txt', b'world')
    z.comment = b'end'
items = [jpg, pdf, png, archive.getvalue()]
for data in items:
    for split in (2, len(data)-2):
        source = bytes(1048576 - 512 - split) + data + bytes(900)
        rows = scan(exe, source, 'deep')
        assert len(rows) == 1 and extract(source, rows[0]) == data, rows
source = b'%PDF-broken' + bytes(4096) + b''.join(items)
rows = scan(exe, source, 'deep')
assert [extract(source, r) for r in rows] == items
assert not scan(exe, bytes(4096), 'deep')
assert not scan(exe, bytes(4096), 'quick', expected=3)
assert not scan(exe, bytes(512), 'quick', 512, expected=2)
assert not scan(exe, bytes(1024), 'invalid', expected=2)
print('Passed carving, cross-block, truncated data and invalid-input checks.')
