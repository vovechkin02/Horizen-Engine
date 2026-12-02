#!/usr/bin/env python3
"""Run the opt-in Horizen Priority 10 loopback fixture in two actual Unity players."""
import argparse
import json
import os
import pathlib
import subprocess
import sys
import time


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--server", required=True, type=pathlib.Path)
    parser.add_argument("--client", required=True, type=pathlib.Path)
    parser.add_argument("--logs", required=True, type=pathlib.Path)
    parser.add_argument("--port", type=int, default=18820)
    parser.add_argument("--timeout", type=float, default=120)
    parser.add_argument("--signed-reconnect", action="store_true", help="Run Priority 25 with a fresh loopback issuer and replay/reconnect checks.")
    parser.add_argument("--verify-release", action="store_true", help="Require matching sealed release receipts and integrity inventories before launching.")
    parser.add_argument("--graphical-client", action="store_true", help="Run client with graphics enabled; requires a working desktop/display.")
    args = parser.parse_args()
    if not 1 <= args.port <= 65535 or not 5 <= args.timeout <= 600:
        parser.error("invalid port or timeout")
    server = args.server.resolve(strict=True)
    client = args.client.resolve(strict=True)
    logs = args.logs.resolve()
    if not server.is_file() or not client.is_file():
        parser.error("provide player executables, not directories")
    proof = None
    if args.verify_release:
        from release_bundle import verify_pair
        try:
            proof = verify_pair(server, client)
            if not args.signed_reconnect or proof['entryPoint'] != 'scripts/network_priority25_qualification':
                raise ValueError('strict release qualification requires the signed reconnect fixture and --signed-reconnect')
        except (OSError, ValueError, KeyError, TypeError) as error:
            parser.error(str(error))
    if proof and (logs == server.parent or server.parent in logs.parents or logs == client.parent or client.parent in logs.parents):
        parser.error('store qualification logs outside the sealed player directories')
    logs.mkdir(parents=True, exist_ok=False)
    processes = []
    deadline = time.monotonic() + args.timeout

    def start(executable, role, label=None, credentials=None):
        path = logs / ((label or role) + ".log")
        environment = os.environ.copy()
        for name in ("HORIZEN_ADMISSION_KEY", "HORIZEN_ADMISSION_AUDIENCE", "HORIZEN_ADMISSION_TICKET"):
            environment.pop(name, None)
        environment.update(credentials or {})
        flags = [] if role == "client" and args.graphical_client else ["-batchmode", "-nographics"]
        process = subprocess.Popen([
            str(executable), *flags, "-logFile", str(path),
            "-horizenRole", role, "-horizenPort", str(args.port),
            "-horizenAddress", "127.0.0.1", "-horizenListenAddress", "127.0.0.1",
        ], cwd=str(executable.parent), env=environment)
        processes.append(process)
        return process, path

    def contents(path):
        return path.read_text(encoding="utf-8", errors="replace") if path.exists() else ""

    def wait_marker(process, path, marker):
        while time.monotonic() < deadline:
            if marker in (line.strip() for line in contents(path).splitlines()):
                return
            if process.poll() is not None:
                raise RuntimeError(f"{path.name}: exited {process.returncode} before {marker}")
            time.sleep(0.1)
        raise TimeoutError(f"{path.name}: missing {marker}")

    try:
        if args.signed_reconnect:
            from admission_issuer import issue, new_deployment
            key, audience = new_deployment()
            host, host_log = start(server, "server", credentials={"HORIZEN_ADMISSION_KEY": key, "HORIZEN_ADMISSION_AUDIENCE": audience})
            wait_marker(host, host_log, "HORIZEN_QUALIFICATION_SERVER_READY")
            first_ticket = issue(key, audience, "qualification-player", 120)
            peer, peer_log = start(client, "client", "first-client", {"HORIZEN_ADMISSION_TICKET": first_ticket})
            wait_marker(peer, peer_log, "HORIZEN_QUALIFICATION_FIRST_PASS")
            wait_marker(host, host_log, "HORIZEN_QUALIFICATION_RECONNECT_READY")
            replay, replay_log = start(client, "client", "replay-client", {"HORIZEN_ADMISSION_TICKET": first_ticket})
            wait_marker(replay, replay_log, "HORIZEN_QUALIFICATION_CREDENTIAL_REJECTED")
            if replay.wait(timeout=max(0.1, deadline-time.monotonic())) != 0:
                raise RuntimeError("Replay rejection did not exit cleanly.")
            peer, peer_log = start(client, "client", "reconnected-client", {"HORIZEN_ADMISSION_TICKET": issue(key, audience, "qualification-player", 120)})
            wait_marker(peer, peer_log, "HORIZEN_QUALIFICATION_CLIENT_PASS")
        else:
            host, host_log = start(server, "server")
            wait_marker(host, host_log, "HORIZEN_QUALIFICATION_SERVER_READY")
            peer, peer_log = start(client, "client")
            wait_marker(peer, peer_log, "HORIZEN_QUALIFICATION_CLIENT_PASS")
        wait_marker(host, host_log, "HORIZEN_QUALIFICATION_SERVER_PASS")
        for process in processes:
            code = process.wait(timeout=max(0.1, deadline - time.monotonic()))
            if code != 0:
                raise RuntimeError(f"player exited with code {code}")
        if proof:
            # Do not claim a successful integrity-qualified run if the payload changed during execution.
            if verify_pair(server, client) != proof:
                raise RuntimeError('release manifests changed during qualification')
            (logs / 'qualification.json').write_text(json.dumps({**proof, 'result': 'passed', 'fixture': 'signed-reconnect', 'graphicalClient': args.graphical_client}, indent=2) + '\n', encoding='utf-8')
        print(f"PASS: both fixture markers and exit codes verified; logs: {logs}")
        return 0
    except (OSError, ValueError, RuntimeError, TimeoutError, subprocess.TimeoutExpired) as error:
        print(f"FAIL: {error}; logs: {logs}", file=sys.stderr)
        return 1
    finally:
        for process in processes:
            if process.poll() is None:
                process.terminate()
        for process in processes:
            if process.poll() is None:
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()


if __name__ == "__main__":
    raise SystemExit(main())
