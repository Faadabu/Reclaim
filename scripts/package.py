"""Create a self-contained preview archive with a known test image."""
from hashlib import sha256
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED
import argparse

root = Path(__file__).resolve().parents[1]
build = root / 'build'


def package(target, artifact):
    members = {'START-HERE.txt': (root/'docs/START-HERE.txt').read_bytes(),
               'LICENSE': (root/'LICENSE').read_bytes(),
               'README.md': (root/'README.md').read_bytes(),
               'Demo.img': (build/'Demo.img').read_bytes()}
    if len(members['Demo.img']) != 32 * 1024 * 1024 or members['Demo.img'][3:11] != b'NTFS    ':
        raise ValueError('Generate the demo with tests/real_ntfs.py first.')
    for name in ['Reclaim.exe', 'Reclaim.Engine.exe']:
        if artifact:
            with ZipFile(artifact) as source:
                data = source.read('build/' + name)
        else:
            data = (build/name).read_bytes()
        if data[:2] != b'MZ':
            raise ValueError('Expected Windows binary for ' + name)
        members[name] = data
    members['SHA256SUMS.txt'] = ''.join(
        sha256(v).hexdigest() + '  ' + n + '\\r\\n' for n, v in members.items()).encode()
    with ZipFile(target, 'x', compression=ZIP_DEFLATED, compresslevel=9) as output:
        for name, data in members.items():
            output.writestr('Reclaim/' + name, data)
    with ZipFile(target) as archive:
        for name, data in members.items():
            if archive.read('Reclaim/' + name) != data:
                raise ValueError('Verification failed for ' + name)
    print('Verified', target)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--artifact', type=Path, help='Windows workflow ZIP from this revision')
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    package(args.output, args.artifact)
