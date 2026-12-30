"""Linux integration test. Requires ntfs-3g and libntfs-3g.so.89."""
import ctypes as c
import subprocess
import sys
import tempfile
from pathlib import Path
from host import scan, extract


def make_image():
    # Never accept a device path. Format only a temporary, newly created file.
    lib = c.CDLL('libntfs-3g.so.89')
    ptr, text = c.c_void_p, c.c_char_p
    lib.ntfs_mount.argtypes = [text, c.c_ulong]
    lib.ntfs_mount.restype = ptr
    lib.ntfs_pathname_to_inode.argtypes = [ptr, ptr, text]
    lib.ntfs_pathname_to_inode.restype = ptr
    lib.ntfs_delete.argtypes = [ptr, text, ptr, ptr, text, c.c_ubyte]
    lib.ntfs_umount.argtypes = [ptr, c.c_int]
    with tempfile.TemporaryDirectory() as folder:
        path = Path(folder) / 'demo.img'
        with path.open('xb') as f:
            f.truncate(32 * 1024 * 1024)
        subprocess.run(['mkntfs', '-F', '-Q', '-s', '512', '-p', '0', '-H', '4',
                        '-S', '32', '-L', 'RECLAIM', path], check=True)
        originals = {'Letter.txt': b'You recovered this letter with Reclaim.\r\n',
                     'Numbers.csv': b'number,square\r\n' + b''.join(
                         f'{i},{i*i}\r\n'.encode() for i in range(24000))}
        for name, data in dict(originals, **{'Live.txt': b'Keep this file.'}).items():
            sample = Path(folder) / name
            sample.write_bytes(data)
            subprocess.run(['ntfscp', path, sample, '/' + name], check=True)
        v = lib.ntfs_mount(bytes(path), 0)
        if not v:
            raise RuntimeError('Cannot open temporary image')
        try:
            for name in originals:
                filename = ('/' + name).encode()
                parent = lib.ntfs_pathname_to_inode(v, None, b'/')
                inode = lib.ntfs_pathname_to_inode(v, None, filename)
                if not parent or not inode or lib.ntfs_delete(
                        v, filename, inode, parent, name.encode('utf-16le'), len(name)):
                    raise RuntimeError('Failed to delete demo data')
        finally:
            if lib.ntfs_umount(v, 0):
                raise RuntimeError('Could not flush demo image')
        return path.read_bytes(), originals


if __name__ == '__main__':
    source, originals = make_image()
    records = scan(sys.argv[1], source)
    print([(r[1], r[2], r[4]) for r in records])
    assert {r[1]: extract(source, r) for r in records} == originals
    print('Verified both deleted files byte for byte. Active file excluded.')
    if len(sys.argv) > 2:
        with Path(sys.argv[2]).open('xb') as f:
            f.write(source)
