"""Tests file integrity and pair compatibility using synthetic builds, not Unity binaries."""
import json
import os
from pathlib import Path
import tempfile
import unittest

from release_bundle import MANIFEST, seal, verify, verify_pair


def build(root, role, **overrides):
    root.mkdir()
    name = 'Horizen.x86_64'
    binary = root / name
    binary.write_bytes(b'fake player')
    data = root / 'Horizen_Data'
    data.mkdir()
    (data / 'globalgamemanagers').write_bytes(b'fake data')
    provenance = dict(engine='0.19.30', game='game', gameVersion='1.0', unity='6000.6.11f1',
                      target='StandaloneLinux64', subtarget=role, development=False, ngoOnly=True,
                      release=True, protocol=25, requireSignedAdmission=True, networkPolicy='recipeDirect',
                      entryPoint='scripts/network_priority25_qualification', scriptingBackend='IL2CPP',
                      vendorFingerprint='a'*64, inputFingerprint='b'*64, contentFingerprint='f'*64, packageLockFingerprint='c'*64,
                      manifestFingerprint='d'*64, scenes=['Assets/Bootstrap.unity'])
    provenance.update(overrides)
    (root / (name + '.horizen-build.json')).write_text(json.dumps(provenance), encoding='utf-8')
    return binary


class ReleaseBundleTests(unittest.TestCase):
    def test_seal_verify_and_reject_overwrite(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / 'build'
            binary = build(root, 'Server')
            digest = seal(root, binary.name)
            doc, verified = verify(root, digest)
            self.assertEqual(verified, digest)
            self.assertEqual(len(doc['files']), 3)
            with self.assertRaises(ValueError):
                seal(root, binary.name)
            with self.assertRaisesRegex(ValueError, 'digest mismatch'):
                verify(root, '0'*64)

    def test_changed_missing_and_unexpected_files_fail(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / 'build'
            binary = build(root, 'Player')
            seal(root, binary.name)
            extra = root / 'injected.dll'
            extra.write_bytes(b'extra')
            with self.assertRaisesRegex(ValueError, 'inventory differs'):
                verify(root)
            extra.unlink()
            binary.write_bytes(b'changed')
            with self.assertRaisesRegex(ValueError, 'inventory differs'):
                verify(root)
            binary.unlink()
            with self.assertRaisesRegex(ValueError, 'inventory differs'):
                verify(root)

    def test_pair_checks_role_and_manifest_not_target_specific_inputs(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            server = build(root / 'server', 'Server')
            client = build(root / 'client', 'Player', inputFingerprint='e'*64)
            seal(server.parent, server.name); seal(client.parent, client.name)
            self.assertEqual(verify_pair(server, client)['protocol'], 25)
            with self.assertRaisesRegex(ValueError, 'Server and standalone Player'):
                verify_pair(client, server)
            wrong = build(root / 'wrong', 'Player', protocol=26)
            seal(wrong.parent, wrong.name)
            with self.assertRaisesRegex(ValueError, 'protocol'):
                verify_pair(server, wrong)

    def test_unqualified_receipt_and_duplicate_json_rejected(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / 'build'
            binary = build(root, 'Player', requireSignedAdmission=False)
            with self.assertRaisesRegex(ValueError, 'strict signed'):
                seal(root, binary.name)
            receipt = root / (binary.name + '.horizen-build.json')
            receipt.write_text('{"release":true,"release":false}', encoding='utf-8')
            with self.assertRaisesRegex(ValueError, 'duplicate JSON'):
                seal(root, binary.name)
            self.assertFalse((root / MANIFEST).exists())

    @unittest.skipIf(os.name == 'nt', 'symbolic links may require Windows administrator privileges')
    def test_links_and_case_collisions_rejected(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / 'build'
            binary = build(root, 'Server')
            link = root / 'link'
            link.symlink_to(binary)
            with self.assertRaisesRegex(ValueError, 'symbolic link'):
                seal(root, binary.name)
            link.unlink()
            (root / 'extra').write_bytes(b'a')
            (root / 'EXTRA').write_bytes(b'b')
            with self.assertRaisesRegex(ValueError, 'case-insensitive'):
                seal(root, binary.name)

    def test_manifest_path_traversal_is_not_read(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / 'build'
            binary = build(root, 'Player')
            seal(root, binary.name)
            path = root / MANIFEST
            doc = json.loads(path.read_text())
            doc['files'][0]['path'] = '../untrusted'
            path.write_text(json.dumps(doc), encoding='utf-8')
            with self.assertRaisesRegex(ValueError, 'inventory differs'):
                verify(root)


if __name__ == '__main__':
    unittest.main()
