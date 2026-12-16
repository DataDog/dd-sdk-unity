# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

"""Build exported UTF tests with xcodebuild and run them on an owned iOS Simulator.
"""
import json
import plistlib
import shlex
import subprocess
import sys
import uuid
from pathlib import Path
from typing import NotRequired, TypedDict

from dd_sdk_unity.scripts.common.apple.xcode import run_xcodebuild
from dd_sdk_unity.scripts.common.log import get_default_logger
from dd_sdk_unity.scripts.common.native_player import run_native_player
from dd_sdk_unity.scripts.common.shell import stop_process

RESULT_FILENAME = 'nunit-integration-test-ios.xml'


class _SimulatorRuntime(TypedDict):
    identifier: str
    version: str
    isAvailable: NotRequired[bool]


class _SimulatorDevice(TypedDict):
    deviceTypeIdentifier: str
    isAvailable: NotRequired[bool]


def _capture(*command: str) -> str:
    return subprocess.check_output(command, text=True).strip()


def _run(command: list[str], log_path: str | Path) -> None:
    log = get_default_logger()
    log.info('Running: ' + shlex.join(command))
    with Path(log_path).open('a') as output:
        output.write('$ ' + shlex.join(command) + '\n')
        output.flush()
        process = subprocess.Popen(command, stdout=output, stderr=subprocess.STDOUT,
                                   stdin=subprocess.DEVNULL, start_new_session=True)
        try:
            result = process.wait()
            if result:
                tail = '\n'.join(Path(log_path).read_text(errors='replace').splitlines()[-30:])
                raise RuntimeError(f'Command exited with {result}; see {log_path}\n{tail}')
        finally:
            stop_process(process)


def _simulator_type(runtimes: list[_SimulatorRuntime], devices: dict[str, list[_SimulatorDevice]]) -> tuple[str, str]:
    candidates = [r for r in runtimes if r.get('isAvailable') and
                  r.get('identifier', '').startswith('com.apple.CoreSimulator.SimRuntime.iOS-')]
    candidates.sort(key=lambda r: tuple(int(part) for part in r['version'].split('.')), reverse=True)
    for runtime in candidates:
        phones = [d for d in devices.get(runtime['identifier'], [])
                  if d.get('isAvailable') and 'iPhone' in d.get('deviceTypeIdentifier', '')]
        if phones:
            return runtime['identifier'], phones[0]['deviceTypeIdentifier']
    raise RuntimeError('No available iOS runtime with an iPhone device type; check simctl list devices available')


def run_simulator_tests(export_path: str | Path, nunit_path: str | Path, log_path: str | Path) -> None:
    log = get_default_logger()
    export_path = Path(export_path)
    if not (export_path / 'Unity-iPhone.xcodeproj').is_dir():
        raise RuntimeError(f'Unity did not export an Xcode project to {export_path}')
    runtimes = json.loads(_capture('xcrun', 'simctl', 'list', 'runtimes', 'available', '-j'))['runtimes']
    devices = json.loads(_capture('xcrun', 'simctl', 'list', 'devices', 'available', '-j'))['devices']
    runtime, device_type = _simulator_type(runtimes, devices)
    udid = _capture('xcrun', 'simctl', 'create', 'Datadog Integration Tests ' + uuid.uuid4().hex[:8],
                    device_type, runtime)
    log.info(f'Created owned iOS Simulator {udid}, runtime {runtime}')
    cleanup_errors = []
    try:
        derived = export_path.parent / 'ios-derived-data'
        workspace = export_path / 'Unity-iPhone.xcworkspace'
        project_args = ['-workspace', str(workspace)] if workspace.is_dir() else [
            '-project', str(export_path / 'Unity-iPhone.xcodeproj')]
        run_xcodebuild(str(export_path), [*project_args, '-scheme', 'Unity-iPhone', '-configuration', 'Debug',
              '-sdk', 'iphonesimulator', '-destination', f'platform=iOS Simulator,id={udid}',
              '-derivedDataPath', str(derived), 'CODE_SIGNING_ALLOWED=NO', 'build'])
        apps = list((derived / 'Build/Products/Debug-iphonesimulator').glob('*.app'))
        if len(apps) != 1:
            raise RuntimeError(f'Expected one built test app, found {apps}')
        with (apps[0] / 'Info.plist').open('rb') as info:
            bundle_id = plistlib.load(info)['CFBundleIdentifier']
        _run(['xcrun', 'simctl', 'boot', udid], log_path)
        _run(['xcrun', 'simctl', 'bootstatus', udid, '-b'], log_path)
        _run(['xcrun', 'simctl', 'install', udid, str(apps[0])], log_path)
        container = Path(_capture('xcrun', 'simctl', 'get_app_container', udid, bundle_id, 'data'))
        result_path = container / 'Documents' / RESULT_FILENAME
        log_path = Path(log_path)
        player_log = log_path.with_name(log_path.stem + '-player.log')

        def terminate_player() -> None:
            try:
                subprocess.run(['xcrun', 'simctl', 'terminate', udid, bundle_id], timeout=15, check=False,
                               stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            except (OSError, subprocess.TimeoutExpired) as error:
                cleanup_errors.append(str(error))

        run_native_player(
            ['xcrun', 'simctl', 'launch', '--console-pty', udid, bundle_id],
            result_path, nunit_path, player_log, child_env_prefix='SIMCTL_CHILD_',
            terminate_player=terminate_player,
        )
    finally:
        primary_error = sys.exc_info()[0] is not None
        # The simulator was created by this run, so never shut down a user's device.
        try:
            subprocess.run(['xcrun', 'simctl', 'shutdown', udid], timeout=30, check=False,
                           stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        except (OSError, subprocess.TimeoutExpired) as error:
            cleanup_errors.append(str(error))
        finally:
            try:
                subprocess.run(['xcrun', 'simctl', 'delete', udid], timeout=30, check=True)
            except (OSError, subprocess.SubprocessError) as error:
                cleanup_errors.append(str(error))
        if cleanup_errors:
            message = f'Owned Simulator {udid} cleanup failed: ' + '; '.join(cleanup_errors)
            log.error(message)
            if not primary_error:
                raise RuntimeError(message)
