"""Process orchestration unit tests (mock executables, not Unity tests)."""
import os
import pathlib
import subprocess
import sys
import tempfile
import unittest


@unittest.skipIf(os.name == "nt", "Mock executable shebang is POSIX-only")
class QualificationLauncherTests(unittest.TestCase):
    def run_fixture(self, client_passes):
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            server = root / "server"
            client = root / "client"
            server.write_text("#!/usr/bin/env python3\nimport pathlib,sys,time\np=pathlib.Path(sys.argv[sys.argv.index('-logFile')+1])\np.write_text('HORIZEN_QUALIFICATION_SERVER_READY\\n')\nfor _ in range(100):\n q=p.parent/'client.log'\n if q.exists() and 'HORIZEN_QUALIFICATION_CLIENT_PASS' in q.read_text():\n  p.write_text(p.read_text()+'HORIZEN_QUALIFICATION_SERVER_PASS\\n');sys.exit(0)\n time.sleep(.03)\nsys.exit(1)\n", encoding="utf-8")
            client.write_text("#!/usr/bin/env python3\nimport pathlib,sys\np=pathlib.Path(sys.argv[sys.argv.index('-logFile')+1])\np.write_text(" + repr("HORIZEN_QUALIFICATION_CLIENT_PASS\n" if client_passes else "failed\n") + ")\nsys.exit(" + ("0" if client_passes else "2") + ")\n", encoding="utf-8")
            server.chmod(0o755)
            client.chmod(0o755)
            logs = root / "logs"
            command = [sys.executable, str(pathlib.Path(__file__).with_name("qualify_players.py")), "--server", str(server), "--client", str(client), "--logs", str(logs), "--timeout", "10"]
            result = subprocess.run(command, capture_output=True, text=True, timeout=20)
            self.assertTrue((logs / "server.log").exists())
            self.assertTrue((logs / "client.log").exists())
            return result

    def test_both_markers_and_exit_codes_required(self):
        result = self.run_fixture(True)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("PASS:", result.stdout)

    def test_failed_client_stops_qualification(self):
        result = self.run_fixture(False)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("FAIL:", result.stderr)


    def test_signed_reconnect_isolates_issuer_and_reuses_only_replay_ticket(self):
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            player = root / "player"
            player.write_text(r"""#!/usr/bin/env python3
import hashlib,os,pathlib,sys,time
p=pathlib.Path(sys.argv[sys.argv.index('-logFile')+1])
role=sys.argv[sys.argv.index('-horizenRole')+1]
if role=='server':
 assert os.environ.get('HORIZEN_ADMISSION_KEY') and os.environ.get('HORIZEN_ADMISSION_AUDIENCE') and 'HORIZEN_ADMISSION_TICKET' not in os.environ
 p.write_text('HORIZEN_QUALIFICATION_SERVER_READY\n')
 for _ in range(200):
  q=p.parent/'first-client.log'
  if q.exists() and 'HORIZEN_QUALIFICATION_FIRST_PASS' in q.read_text():
   p.write_text(p.read_text()+'HORIZEN_QUALIFICATION_RECONNECT_READY\n');break
  time.sleep(.02)
 else:sys.exit(2)
 for _ in range(200):
  q=p.parent/'reconnected-client.log'
  if q.exists() and 'HORIZEN_QUALIFICATION_CLIENT_PASS' in q.read_text():
   p.write_text(p.read_text()+'HORIZEN_QUALIFICATION_SERVER_PASS\n');sys.exit(0)
  time.sleep(.02)
 sys.exit(3)
assert 'HORIZEN_ADMISSION_KEY' not in os.environ and 'HORIZEN_ADMISSION_AUDIENCE' not in os.environ
credential=os.environ['HORIZEN_ADMISSION_TICKET'];digest=hashlib.sha256(credential.encode()).hexdigest();proof=p.parent/'first.digest'
if p.name=='first-client.log':
 proof.write_text(digest);p.write_text('HORIZEN_QUALIFICATION_FIRST_PASS\n')
elif p.name=='replay-client.log':
 assert proof.read_text()==digest;p.write_text('HORIZEN_QUALIFICATION_CREDENTIAL_REJECTED\n')
else:
 assert proof.read_text()!=digest;p.write_text('HORIZEN_QUALIFICATION_CLIENT_PASS\n')
""", encoding="utf-8")
            player.chmod(0o755)
            result = subprocess.run([sys.executable, str(pathlib.Path(__file__).with_name("qualify_players.py")), "--server", str(player), "--client", str(player), "--logs", str(root / "logs"), "--timeout", "10", "--signed-reconnect"], capture_output=True, text=True, timeout=20)
            self.assertEqual(result.returncode, 0, result.stderr)


if __name__ == "__main__":
    unittest.main()
