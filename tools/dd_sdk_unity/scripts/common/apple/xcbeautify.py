# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

"""Run Apple build tools with formatted output and propagate pipeline failures."""

import shlex
import subprocess

from dd_sdk_unity.scripts.common.log import get_default_logger
from dd_sdk_unity.scripts.common.shell import stop_process


def run_with_xcbeautify(
    command: list[str], *, cwd: str | None = None, env: dict[str, str] | None = None,
    preserve_unbeautified: bool = False,
) -> int:
    formatter = ['xcbeautify', '--disable-logging']
    if preserve_unbeautified:
        formatter.append('--preserve-unbeautified')
    pipeline = shlex.join(command) + ' 2>&1 | ' + shlex.join(formatter)
    get_default_logger().info('Running: ' + pipeline)
    process = subprocess.Popen(
        ['bash', '-o', 'pipefail', '-c', pipeline], cwd=cwd, env=env,
        stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL, start_new_session=True,
    )
    try:
        return process.wait()
    finally:
        stop_process(process)
