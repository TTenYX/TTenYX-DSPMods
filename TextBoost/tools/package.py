"""Build the Thunderstore archive for TextBoost; no network, auth or upload.

Layout matches the published TTenYX packages: a flat root with the DLL, README, CHANGELOG and
icon. r2modman installs the DLL into its own BepInEx/plugins folder; tcli injects manifest.json
from thunderstore.toml at publish time.
"""
import hashlib
import json
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def main() -> int:
    manifest = json.loads((ROOT / 'manifest.json').read_text(encoding='utf-8'))
    name = f"{manifest['name']}-{manifest['version_number']}.zip"
    dll = ROOT / 'bin/Release/netstandard2.1/TextBoost.dll'
    if not dll.exists():
        raise SystemExit('build the plugin first: dotnet build TextBoost.csproj -c Release')
    out = ROOT / 'dist' / name
    out.parent.mkdir(exist_ok=True)
    members = [
        ('TextBoost.dll', dll),
        ('icon.png', ROOT / 'icon.png'),
        ('README.md', ROOT / 'README.md'),
        ('CHANGELOG.md', ROOT / 'CHANGELOG.md'),
        ('manifest.json', ROOT / 'manifest.json'),
    ]
    for _, path in members:
        if not path.exists():
            raise SystemExit(f'missing {path}')
    with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
        for arc, path in members:
            z.write(path, arc)
    with zipfile.ZipFile(out) as z:
        names = set(z.namelist())
        for arc, path in members:
            if arc not in names:
                raise SystemExit(f'missing member {arc}')
            if z.read(arc) != path.read_bytes():
                raise SystemExit(f'member differs: {arc}')
        if any(n.endswith('/') for n in names):
            raise SystemExit('unexpected directory in package root')
    digest = hashlib.sha256(out.read_bytes()).hexdigest()
    print(f'{name} | {out.stat().st_size} bytes | sha256={digest}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
