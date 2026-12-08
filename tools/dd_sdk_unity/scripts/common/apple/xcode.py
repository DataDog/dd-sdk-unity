# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2025-Present Datadog, Inc.

"""
Invoke xcodebuild with formatted output.
"""
import subprocess

from dd_sdk_unity.scripts.common.apple.xcbeautify import run_with_xcbeautify


def run_xcodebuild(cwd: str, args: list[str]) -> None:
    command = ['xcodebuild', *args]
    result = run_with_xcbeautify(command, cwd=cwd)
    if result:
        raise subprocess.CalledProcessError(result, command)
