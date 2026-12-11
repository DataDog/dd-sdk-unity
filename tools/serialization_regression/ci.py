# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

"""Run the comparison on the repository's licensed macOS CI runner."""
import argparse
import json
import platform
import subprocess
import sys
from pathlib import Path

from dd_sdk_unity.scripts.common.log import init_logger
from dd_sdk_unity.scripts.common.unity import UnityCli, resolve_unity_install

HERE = Path(__file__).resolve().parent
VERSION = "6000.2.15f1"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--backend", choices=["mono", "il2cpp"], required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    init_logger()
    cli = UnityCli.require()
    modules = ["mac-il2cpp"] if args.backend == "il2cpp" else []
    editor = resolve_unity_install(cli.list_installs(), VERSION)
    if editor is None:
        editor = cli.install_version(VERSION, modules)
    else:
        cli.install_modules(editor.version, modules)
    args.output.mkdir(parents=True, exist_ok=True)
    (args.output / "environment.json").write_text(json.dumps({
        "unity": str(editor.version), "architecture": editor.architecture,
        "backend": args.backend, "platform": platform.platform(),
        "python": platform.python_version(),
        "xcode": subprocess.check_output(["xcodebuild", "-version"], text=True).strip(),
    }, indent=2) + "\n")
    command = [sys.executable, str(HERE / "run.py"), "--unity", editor.editor_path,
               "--backend", args.backend, "--output", str(args.output)]
    if args.backend == "il2cpp":
        command += ["--cases", "before-high", "fixed-high", "current-high"]
    return subprocess.run(command, check=False).returncode


if __name__ == "__main__":
    raise SystemExit(main())
