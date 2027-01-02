from pathlib import Path
import argparse
import hashlib
import json
import zipfile

parser = argparse.ArgumentParser(description='Package a local, unsigned AutoMiner test build.')
parser.add_argument('destination', type=Path)
parser.add_argument('--test', action='store_true', help='Queue verified dist ZIP for silent TEST import after game exit')
args = parser.parse_args()
root = Path(__file__).resolve().parent.parent
dll = root / 'bin' / 'Release' / 'netstandard2.1' / 'AutoMiner.dll'
manifest = json.loads((root / 'manifest.json').read_text(encoding='utf-8'))
if manifest['name'] != 'AutoMiner' or len(manifest['description']) > 250:
    raise ValueError('Unexpected manifest')
args.destination.parent.mkdir(parents=True, exist_ok=True)
with zipfile.ZipFile(args.destination, 'x', zipfile.ZIP_DEFLATED) as archive:
    archive.write(dll, dll.name)
    for name in ('manifest.json', 'icon.png', 'README.md', 'CHANGELOG.md', 'assets/autominer-ui.png'):
        archive.write(root / name, name)
with zipfile.ZipFile(args.destination) as archive:
    if archive.testzip() is not None or archive.read(dll.name) != dll.read_bytes():
        raise ValueError('Archive verification failed')
digest = hashlib.sha256(args.destination.read_bytes()).hexdigest()
print(f'SHA256 {digest}')
if args.test:
    from auto_deploy_after_exit import queue
    print(f'TEST worker pid={queue(args.destination, digest)}')
