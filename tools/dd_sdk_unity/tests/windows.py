# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

"""Run an exported Windows x64 test player and collect its NUnit results."""
from pathlib import Path
from tempfile import TemporaryDirectory

from dd_sdk_unity.scripts.common.native_player import run_native_player


def run_windows_tests(export_path: Path, nunit_path: str, log_path: Path) -> None:
    executable = export_path / 'PlayerWithTests.exe'
    if not executable.is_file():
        raise RuntimeError(f'Windows test player not found: {executable}')

    with TemporaryDirectory(prefix='datadog-windows-tests-') as result_dir:
        result_path = Path(result_dir).resolve() / 'results.xml'
        run_native_player([str(executable), '-batchmode', '-nographics', '-logFile', '-'],
                          result_path, nunit_path, log_path)
