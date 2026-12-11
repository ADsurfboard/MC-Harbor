"""Check published asset names and SHA-256 digests against the release manifest."""
from __future__ import annotations
import argparse
import hashlib
import json
from pathlib import Path

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('metadata', type=Path)
    parser.add_argument('--checksums', required=True, type=Path)
    args = parser.parse_args()
    release = json.loads(args.metadata.read_text(encoding='utf-8'))
    checksums = {}
    for line in args.checksums.read_text(encoding='utf-8').splitlines():
        checksum, name = line.split('  ', 1)
        if len(checksum) != 64 or any(c not in '0123456789abcdef' for c in checksum):
            raise SystemExit('Invalid SHA-256 entry')
        if name in checksums or Path(name).name != name:
            raise SystemExit('Duplicate or non-basename asset entry')
        checksums[name] = 'sha256:' + checksum
    checksums[args.checksums.name] = 'sha256:' + hashlib.sha256(args.checksums.read_bytes()).hexdigest()
    assets = release.get('assets', [])
    if len(assets) != len(checksums) or {a['name'] for a in assets} != set(checksums):
        raise SystemExit('Published asset names do not match the checksum manifest')
    for asset in assets:
        if asset.get('state') != 'uploaded' or asset.get('size', 0) <= 0 or asset.get('digest') != checksums[asset['name']]:
            raise SystemExit('Published asset state or SHA-256 mismatch: ' + asset['name'])
    print(f'PASS: {len(assets)} published asset names, upload states and SHA-256 digests')

if __name__ == '__main__':
    main()
