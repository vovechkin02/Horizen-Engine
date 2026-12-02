#!/usr/bin/env python3
"""Inventory and verify an isolated Horizen release build directory.

This is a local SHA-256 integrity manifest, not a digital signature or a native
security certification. Distribute the manifest digest through a trusted channel.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import stat

MANIFEST = 'horizen-release.json'
HEX = re.compile(r'[0-9a-f]{64}\Z')
MAX_FILES = 100000
MAX_MANIFEST = 32 * 1024 * 1024


def sha256(path):
    digest = hashlib.sha256()
    with path.open('rb') as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b''):
            digest.update(chunk)
    return digest.hexdigest()


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError('duplicate JSON key: ' + key)
        result[key] = value
    return result


def load_json(path):
    if path.stat().st_size > MAX_MANIFEST:
        raise ValueError('JSON exceeds size limit: ' + path.name)
    def invalid(value):
        raise ValueError('invalid JSON constant: ' + value)
    result = json.loads(path.read_text(encoding='utf-8-sig'), object_pairs_hook=unique_object, parse_constant=invalid)
    if not isinstance(result, dict):
        raise ValueError('expected a JSON object: ' + path.name)
    return result


def safe_root(root):
    root = Path(os.path.abspath(root))
    for part in (root, *root.parents):
        info = part.lstat()
        if stat.S_ISLNK(info.st_mode) or getattr(info, 'st_file_attributes', 0) & 0x400:
            raise ValueError('symbolic link or reparse point in release path')
    if not root.is_dir():
        raise ValueError('expected a build directory')
    return root


def inventory(root):
    """Walk without following links. Only regular files and directories are accepted."""
    entries = []
    names = set()
    for directory, folders, files in os.walk(root, followlinks=False, onerror=lambda error: (_ for _ in ()).throw(error)):
        for name in folders + files:
            path = Path(directory) / name
            info = path.lstat()
            relative = path.relative_to(root).as_posix()
            if any(ord(c) < 32 for c in relative) or '\\' in relative or ':' in relative:
                raise ValueError('unsupported release path: ' + repr(relative))
            if relative.casefold() in names:
                raise ValueError('case-insensitive path collision: ' + relative)
            names.add(relative.casefold())
            if stat.S_ISLNK(info.st_mode) or getattr(info, 'st_file_attributes', 0) & 0x400:
                raise ValueError('release contains a symbolic link or reparse point: ' + relative)
            if name in folders:
                if not stat.S_ISDIR(info.st_mode):
                    raise ValueError('invalid release directory: ' + relative)
                continue
            if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1:
                raise ValueError('release contains a nonregular or hard-linked file: ' + relative)
            if relative == MANIFEST:
                continue
            if len(entries) >= MAX_FILES:
                raise ValueError('release file capacity exceeded')
            digest = sha256(path)
            after = path.stat()
            if (info.st_size, info.st_mtime_ns, info.st_ino) != (after.st_size, after.st_mtime_ns, after.st_ino):
                raise ValueError('release file changed while hashing: ' + relative)
            entries.append({'path': relative, 'size': info.st_size, 'sha256': digest})
    return sorted(entries, key=lambda row: row['path'])


def receipt(root, executable, entries):
    if not isinstance(executable, str) or not executable or Path(executable).name != executable or '/' in executable or '\\' in executable or ':' in executable:
        raise ValueError('executable must be a file name in the release root')
    paths = {row['path'] for row in entries}
    receipt_name = executable + '.horizen-build.json'
    if executable not in paths or receipt_name not in paths:
        raise ValueError('missing player executable or build receipt')
    if sorted(path for path in paths if path.endswith('.horizen-build.json')) != [receipt_name]:
        raise ValueError('expected exactly one build receipt')
    data_prefix = Path(executable).stem + '_Data/'
    if not any(path.startswith(data_prefix) for path in paths):
        raise ValueError('missing Unity player data')
    data = load_json(root / receipt_name)
    for key in ('engine', 'game', 'gameVersion', 'unity', 'entryPoint', 'scriptingBackend'):
        if not isinstance(data.get(key), str) or not data[key].strip():
            raise ValueError('missing build receipt field: ' + key)
    for key in ('vendorFingerprint', 'inputFingerprint', 'contentFingerprint', 'packageLockFingerprint', 'manifestFingerprint'):
        if not isinstance(data.get(key), str) or not HEX.fullmatch(data[key]):
            raise ValueError('missing or invalid build fingerprint: ' + key)
    if (data.get('release') is not True or data.get('development') is not False or data.get('ngoOnly') is not True
            or data.get('networkPolicy') != 'recipeDirect' or data.get('requireSignedAdmission') is not True):
        raise ValueError('receipt is not a strict signed NGO-only release build')
    if type(data.get('protocol')) is not int or not 1 <= data['protocol'] <= 65535:
        raise ValueError('invalid network protocol')
    if data.get('subtarget') not in ('Server', 'Player'):
        raise ValueError('invalid standalone subtarget')
    targets = {'StandaloneLinux64': '.x86_64', 'StandaloneWindows64': '.exe'}
    if data.get('target') not in targets or not executable.lower().endswith(targets[data['target']]):
        raise ValueError('target does not match executable')
    if not isinstance(data.get('scenes'), list) or not data['scenes'] or not all(isinstance(x, str) and x for x in data['scenes']):
        raise ValueError('missing scene roster')
    return data


def seal(root, executable):
    root = safe_root(root)
    if (root / MANIFEST).exists():
        raise ValueError('release manifest already exists; verify it rather than overwrite')
    entries = inventory(root)
    provenance = receipt(root, executable, entries)
    result = {'schema': 1, 'executable': executable, 'provenance': provenance, 'files': entries}
    data = json.dumps(result, indent=2, sort_keys=True, ensure_ascii=False) + '\n'
    if len(data.encode('utf-8')) > MAX_MANIFEST:
        raise ValueError('release manifest exceeds size limit')
    with (root / MANIFEST).open('x', encoding='utf-8', newline='\n') as stream:
        stream.write(data)
    return sha256(root / MANIFEST)


def verify(root, expected_digest=None):
    root = safe_root(root)
    entries = inventory(root)
    manifest_path = root / MANIFEST
    if not manifest_path.is_file():
        raise ValueError('missing release manifest')
    digest = sha256(manifest_path)
    if expected_digest is not None and (not HEX.fullmatch(expected_digest) or digest != expected_digest):
        raise ValueError('release manifest digest mismatch')
    document = load_json(manifest_path)
    if set(document) != {'schema', 'executable', 'provenance', 'files'} or type(document['schema']) is not int or document['schema'] != 1:
        raise ValueError('unknown release manifest schema')
    recorded = document['files']
    if not isinstance(recorded, list) or any(not isinstance(row, dict) or set(row) != {'path', 'size', 'sha256'} or type(row['size']) is not int for row in recorded):
        raise ValueError('invalid release file inventory')
    if recorded != entries:
        raise ValueError('release file inventory differs (missing, changed or unexpected file)')
    provenance = receipt(root, document['executable'], entries)
    if provenance != document['provenance']:
        raise ValueError('build receipt differs from release manifest')
    return document, digest


def verify_pair(server, client):
    """Require matching game/manifest/protocol and package review across two verified builds."""
    server, client = Path(server), Path(client)
    first, server_digest = verify(server.parent)
    second, client_digest = verify(client.parent)
    if first['executable'] != server.name or second['executable'] != client.name:
        raise ValueError('provided executable does not match sealed release')
    a, b = first['provenance'], second['provenance']
    if a['subtarget'] != 'Server' or b['subtarget'] != 'Player':
        raise ValueError('expected dedicated Server and standalone Player builds')
    for key in ('engine', 'game', 'gameVersion', 'unity', 'protocol', 'entryPoint', 'vendorFingerprint', 'contentFingerprint', 'packageLockFingerprint', 'manifestFingerprint', 'networkPolicy'):
        if a[key] != b[key]:
            raise ValueError('incompatible release pair: ' + key)
    return {'serverManifestSha256': server_digest, 'clientManifestSha256': client_digest, 'entryPoint': a['entryPoint'], 'protocol': a['protocol']}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest='command', required=True)
    create = sub.add_parser('seal'); create.add_argument('root', type=Path); create.add_argument('executable')
    check = sub.add_parser('verify'); check.add_argument('root', type=Path); check.add_argument('--expected-digest')
    pair = sub.add_parser('pair'); pair.add_argument('server', type=Path); pair.add_argument('client', type=Path)
    args = parser.parse_args()
    try:
        if args.command == 'seal':
            print(seal(args.root, args.executable))
        elif args.command == 'verify':
            document, digest = verify(args.root, args.expected_digest)
            print(f"Verified {len(document['files'])} files; manifest SHA-256: {digest}")
        else:
            print(json.dumps(verify_pair(args.server, args.client), indent=2))
        return 0
    except (OSError, ValueError, KeyError, TypeError) as error:
        parser.exit(1, f'Release validation failed: {error}\n')


if __name__ == '__main__':
    raise SystemExit(main())
