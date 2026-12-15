# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

"""Run an exported macOS test player and collect its NUnit results."""
import plistlib
from pathlib import Path
from tempfile import TemporaryDirectory

from dd_sdk_unity.scripts.common.native_player import run_native_player


def run_macos_tests(export_path: Path, nunit_path: str, log_path: Path) -> None:
    contents = export_path / 'PlayerWithTests.app/Contents'
    with (contents / 'Info.plist').open('rb') as info:
        executable = contents / 'MacOS' / plistlib.load(info)['CFBundleExecutable']

    with TemporaryDirectory(prefix='datadog-macos-tests-') as result_dir:
        result_path = Path(result_dir).resolve() / 'results.xml'
        run_native_player([str(executable), '-logFile', '-'], result_path, nunit_path, log_path)
