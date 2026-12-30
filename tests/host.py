"""Test-only in-memory host for the read-only worker."""
import subprocess


def scan(exe, source, mode='quick', base=0, expected=0, bom=False):
    records = []
    with subprocess.Popen([exe, mode, str(len(source)), str(base)],
                          stdin=subprocess.PIPE, stdout=subprocess.PIPE) as proc:
        try:
            for row in proc.stdout:
                op, *fields = row.decode().rstrip('\r\n').split('\t')
                if op == 'H':
                    proc.stdin.write((bytes.fromhex('efbbbf') if bom else b'') + b'RECLAIM')
                    proc.stdin.flush()
                elif op == 'R':
                    pos, n = map(int, fields)
                    assert 0 <= pos <= len(source) - n and 0 < n <= 1048576
                    proc.stdin.write(source[pos:pos+n])
                    proc.stdin.flush()
                elif op == 'P':
                    current, total = map(int, fields)
                    assert 0 <= current <= total
                else:
                    assert op in ('F', 'V')
                    records.append((op, *fields))
        finally:
            proc.stdin.close()
        assert proc.wait(timeout=5) == expected, (proc.returncode, records[:3])
    return records


def extract(source, record):
    op, name, length, date, status, layout = record
    if layout.startswith('@'):
        data = bytes.fromhex(layout[1:])
    else:
        data = b''
        for span in layout.rstrip(',').split(','):
            at, count = map(int, span.split(':'))
            assert 0 < count <= len(source) - at
            data += source[at:at+count]
    assert len(data) == int(length)
    return data
