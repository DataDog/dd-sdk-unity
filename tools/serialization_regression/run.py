# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

"""Capture real SDK requests from stripped Unity players before and after the fix."""
import argparse
import hashlib
import http.server
import io
import json
import os
import shutil
import subprocess
import tarfile
import threading
from pathlib import Path
from typing import TypedDict, override

FIX = "a4dac4e842d113fbb81e5b560070d7d690547b81"
HERE = Path(__file__).resolve().parent
REPO = HERE.parents[1]


class CapturedRequest(TypedDict):
    path: str
    body: str
    bytes: int
    valid: bool
    error: str | None


class CaseResult(TypedDict):
    case: str
    revision: str
    backend: str
    stripping: str
    exit_code: int
    passed: bool
    requests: list[CapturedRequest]
    fetcher_sha256: str


def git(*args: str) -> bytes:
    return subprocess.check_output(["git", *args], cwd=REPO)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--unity", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--backend", choices=["mono", "il2cpp"], default="mono")
    parser.add_argument("--cases", nargs="+", choices=["before-disabled", "before-high", "fixed-high", "current-high"],
                        default=["before-disabled", "before-high", "fixed-high", "current-high"])
    parser.add_argument("--current-ref", default="HEAD", help="Git revision for the current-source regression case")
    args = parser.parse_args()
    args.output = args.output.resolve()
    args.output.mkdir(parents=True, exist_ok=True)
    if args.backend == "il2cpp" and any(case.endswith("-disabled") for case in args.cases):
        parser.error("IL2CPP requires managed stripping; use --cases before-high fixed-high current-high")
    if not hasattr(tarfile, "data_filter"):
        parser.error("Python with tarfile.data_filter is required (3.12+, or a patched 3.11)")
    project = args.output / "project"
    package = project / "Packages" / "com.datadoghq.unity"
    project.mkdir(exist_ok=True)
    editor = project / "Assets/Editor"
    editor.mkdir(parents=True, exist_ok=True)
    shutil.copy2(HERE / "BuildFlagsProbe.cs", editor)
    # Embedded SDK package keeps its exact dependency and assembly definitions.
    (project / "Packages").mkdir(exist_ok=True)
    (project / "Packages/manifest.json").write_text(json.dumps({"dependencies": {
        "com.unity.nuget.newtonsoft-json": "3.2.1",
        **{"com.unity.modules." + name: "1.0.0" for name in [
            "androidjni", "animation", "audio", "imgui", "jsonserialize", "physics",
            "screencapture", "ui", "uielements", "unitywebrequest"]}
    }}, indent=2))
    records: list[CapturedRequest] = []

    class Handler(http.server.BaseHTTPRequestHandler):
        @override
        def log_message(self, format: str, *args: object) -> None:
            pass

        def do_POST(self) -> None:
            body = self.rfile.read(int(self.headers.get("Content-Length", "0")))
            error = None
            try:
                payload = json.loads(body)
                assert payload["data"]["type"] == "precompute-assignments-request"
                attrs = payload["data"]["attributes"]
                assert attrs["env"] == {"name": "integration-test", "dd_env": "integration-test"}
                assert attrs["subject"]["targeting_key"] == "synthetic-subject"
                if self.path == "/attributes":
                    assert attrs["subject"]["targeting_attributes"] == {"plan": "premium"}
                else:
                    assert "targeting_attributes" not in attrs["subject"]
                assert self.headers.get("dd-client-token") == "synthetic-client-token"
                assert self.headers.get("dd-application-id") == "synthetic-application-id"
                assert self.headers.get("Content-Type", "").startswith("application/vnd.api+json")
            except (ValueError, KeyError, TypeError, AssertionError) as exc:
                error = repr(exc)
            records.append({"path": self.path, "body": body.decode(), "bytes": len(body),
                            "valid": error is None, "error": error})
            reply = b'{"data":{"attributes":{"flags":{}}}}' if error is None else b'{"errors":[{"title":"Invalid request"}]}'
            self.send_response(200 if error is None else 400)
            self.send_header("Content-Type", "application/vnd.api+json")
            self.send_header("Content-Length", str(len(reply)))
            self.end_headers()
            self.wfile.write(reply)

    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    summary: list[CaseResult] = []
    (args.output / "results.json").write_text("[]\n")
    try:
        for case in args.cases:
            fixed, stripping = case.split("-", 1)
            revision = git("rev-parse", args.current_ref if fixed == "current" else
                           FIX if fixed == "fixed" else FIX + "^").decode().strip()
            source = args.output / "source"
            shutil.rmtree(source, ignore_errors=True)
            with tarfile.open(fileobj=io.BytesIO(git("archive", revision, "packages/Datadog.Unity"))) as archive:
                archive.extractall(source, filter="data")
            shutil.rmtree(package, ignore_errors=True)
            shutil.copytree(source / "packages/Datadog.Unity", package)
            # Published packages exclude repository NUnit suites and their mock dependencies.
            shutil.rmtree(package / "Tests", ignore_errors=True)
            shutil.copy2(HERE / "FlagsRequestProbe.cs", package / "Runtime/Flags")
            build = args.output / case / "Probe.app"
            build.parent.mkdir(exist_ok=True)
            env = {**os.environ, "FLAGS_PROBE_BACKEND": args.backend,
                   "FLAGS_PROBE_STRIPPING": stripping, "FLAGS_PROBE_BUILD": str(build),
                   "FLAGS_PROBE_URL": f"http://127.0.0.1:{server.server_port}"}
            print(f"Building {case}: {revision} ({args.backend}, stripping={stripping})", flush=True)
            command = [str(args.unity), "-batchmode", "-nographics", "-quit", "-projectPath", str(project),
                       "-buildTarget", "StandaloneOSX", "-executeMethod", "BuildFlagsProbe.Build",
                       "-logFile", str(build.parent / "build.log")]
            result = subprocess.run(command, check=False, env=env, timeout=1800)
            if result.returncode:
                raise RuntimeError(f"{case}: build exited {result.returncode}; see {build.parent / 'build.log'}")
            records.clear()
            executable = next((build / "Contents/MacOS").iterdir())
            print(f"Running {case}", flush=True)
            result = subprocess.run([str(executable), "-batchmode", "-nographics", "-logFile",
                                     str(build.parent / "player.log")], check=False, env=env, timeout=120)
            requests = list(records)
            expected_paths = {"/attributes", "/empty-attributes"}
            valid = (result.returncode == 0 and len(requests) == 2
                     and {r["path"] for r in requests} == expected_paths
                     and all(r["valid"] for r in requests))
            report: CaseResult = {"case": case, "revision": revision, "backend": args.backend,
                      "stripping": stripping, "exit_code": result.returncode,
                      "passed": valid, "requests": requests,
                      "fetcher_sha256": hashlib.sha256((package / "Runtime/Flags/PrecomputeAssignmentsFetcher.cs").read_bytes()).hexdigest()}
            (build.parent / "result.json").write_text(json.dumps(report, indent=2) + "\n")
            summary.append(report)
            (args.output / "results.json").write_text(json.dumps(summary, indent=2) + "\n")
            print(json.dumps(report), flush=True)
    finally:
        server.shutdown()
        server.server_close()
    before = next((r for r in summary if r["case"] == "before-high"), None)
    fixed = next((r for r in summary if r["case"] == "fixed-high"), None)
    if before and fixed:
        reproduced = len(before["requests"]) == 2 and all(r["body"] == "{}" for r in before["requests"])
        controls_passed = all(r["passed"] for r in summary if r["case"] != "before-high")
        reproduced = (reproduced and before["exit_code"] == 0
                      and {r["path"] for r in before["requests"]} == {"/attributes", "/empty-attributes"})
        print(json.dumps({"empty_object_reproduced": reproduced, "fixed_passed": fixed["passed"],
                          "controls_passed": controls_passed}), flush=True)
        return 0 if reproduced and fixed["passed"] and controls_passed else 1
    return 0 if all(r["passed"] for r in summary) else 1


if __name__ == "__main__":
    raise SystemExit(main())
