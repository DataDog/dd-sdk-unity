# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

"""Launch a native integration test player and collect its NUnit results."""
import os
import shlex
import subprocess
import time
from collections.abc import Callable, Iterable
from contextlib import ExitStack
from pathlib import Path

from dd_sdk_unity.scripts.common.log import get_default_logger
from dd_sdk_unity.scripts.common.shell import stop_process
from dd_sdk_unity.scripts.common.xslt import collect_results

PLAYER_RESULTS_TIMEOUT = 600


def _print_player_progress(reader: Iterable[str]) -> None:
    log = get_default_logger()
    for line in reader:
        marker = line.find('[Integration tests]')
        if marker >= 0:
            log.info(line[marker:].rstrip())


def run_native_player(
    command: list[str], result_path: Path, nunit_path: str | Path, log_path: Path,
    *, child_env_prefix: str = '', terminate_player: Callable[[], None] | None = None,
) -> None:
    log = get_default_logger()
    result_path.parent.mkdir(exist_ok=True)
    # Never accept XML left by an earlier app execution.
    result_path.unlink(missing_ok=True)
    result_path.with_suffix('.xml.tmp').unlink(missing_ok=True)
    environment = {**os.environ, child_env_prefix + 'DATADOG_TEST_RESULTS_PATH': str(result_path)}
    log.info(f'Launching test player; player log: {log_path}')

    with log_path.open('w') as output, log_path.open(errors='replace') as reader, ExitStack() as cleanup:
        output.write('$ ' + shlex.join(command) + '\n')
        output.flush()
        process = subprocess.Popen(command, stdout=output, stderr=subprocess.STDOUT, env=environment,
                                   stdin=subprocess.DEVNULL, start_new_session=True)
        cleanup.callback(stop_process, process)
        if terminate_player is not None:
            cleanup.callback(terminate_player)

        started = time.monotonic()
        deadline = started + PLAYER_RESULTS_TIMEOUT
        next_status = started + 60
        while True:
            _print_player_progress(reader)
            if result_path.is_file():
                break
            if process.poll() is not None:
                # The player moves the complete file into place before it quits.
                if result_path.is_file():
                    break
                raise RuntimeError(f'Test player exited with {process.returncode} before writing NUnit XML; see {log_path}')
            now = time.monotonic()
            if now >= deadline:
                raise RuntimeError(f'Test player did not write NUnit results within 10 minutes; see {log_path}')
            if now >= next_status:
                log.info(f'Waiting for NUnit results; player log: {log_path}')
                next_status = now + 60
            time.sleep(0.2)

        _print_player_progress(reader)
        collect_results(result_path, nunit_path)
        log.info(f'Collected NUnit results: {nunit_path}')
