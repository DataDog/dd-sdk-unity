# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2025-Present Datadog, Inc.

"""
Runs integration tests in a sample project's target player, ensuring that the
mock server app is running, the project is configured appropriately to send the
requisite requests to the mock server, and any required device emulators are running.
"""
import argparse
import json
import os
import shutil
import signal
from collections.abc import Generator
from contextlib import contextmanager
from pathlib import Path
from tempfile import TemporaryDirectory
from types import FrameType

from junitparser.junitparser import JUnitXml, TestCase

from dd_sdk_unity.scripts.common import DeviceTarget, TargetPlatform, parse_test_filters
from dd_sdk_unity.scripts.common.apple.simulator import run_simulator_tests
from dd_sdk_unity.scripts.common.log import init_logger
from dd_sdk_unity.scripts.common.simulator import run_default_simulator
from dd_sdk_unity.scripts.common.unity import (
    UnityCli,
    resolve_unity_install,
)
from dd_sdk_unity.scripts.common.xslt import transform_nunit_to_junit
from dd_sdk_unity.scripts.integration_test_setup import IntegrationTestEnvironment
from dd_sdk_unity.tests.macos import run_macos_tests
from dd_sdk_unity.tests.webgl import run_webgl_tests
from dd_sdk_unity.tests.windows import run_windows_tests

__repo_root__ = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..'))

__default_test_project_root__ = os.path.join(__repo_root__, 'samples', 'Datadog Sample')
__default_test_project_unity_version__ = '2022'


@contextmanager
def _integration_test_env(project_path: str, platform: TargetPlatform, target: DeviceTarget) -> Generator[None]:
    # Keep the mock server alive through the complete player run.
    environment = IntegrationTestEnvironment(project_path)
    process = None
    prepared = False
    try:
        process = environment.start()
        prepared = True
        if platform == 'android' and target == 'simulator':
            with run_default_simulator(platform):
                yield
        else:
            yield
    finally:
        if prepared:
            environment.stop(process)

def integration_test(
    unity_version_prefix: str, project_path: str, platform: TargetPlatform,
    target: DeviceTarget, out_junit_path_pattern: str, test_filters: list[str] | None = None,
    scripting_backend: str | None = None,
    *, android_architecture: str | None = None,
) -> int:
    log = init_logger()

    # Check to see if we have the requisite Unity version installed
    unity_cli = UnityCli.require()
    unity_installs = unity_cli.list_installs()
    unity_install = resolve_unity_install(unity_installs, unity_version_prefix)
    if not unity_install:
        raise RuntimeError(f'No Unity version matching {unity_version_prefix} is installed')

    # Ensure that our output path has a 'platform' placeholder
    if r'%(platform)s' not in out_junit_path_pattern:
        root, ext = os.path.splitext(out_junit_path_pattern)
        out_junit_path_pattern = root + r'-%(platform)s' + ext

    # Compute paths to artifact files
    junit_abspath = os.path.abspath(out_junit_path_pattern % {'platform': platform.lower()})
    artifact_dir, junit_filename = os.path.split(junit_abspath)
    junit_filename_noext, _ = os.path.splitext(junit_filename)
    nunit_abspath = os.path.join(artifact_dir, 'nunit-' + junit_filename)
    log_abspath = os.path.join(artifact_dir, junit_filename_noext + '.log')


    for abspath in [junit_abspath, nunit_abspath, log_abspath]:
        if os.path.isfile(abspath):
            log.info(f'Deleting old artifact: {abspath}')
            os.remove(abspath)


    with _integration_test_env(project_path, platform, target):
        # Build and run our Unity project's integration tests in a player.
        log.info(f'Running {platform} integration tests for project {os.path.basename(project_path)} in Unity {unity_install.version}...')
        build_target = {'ios': 'iOS', 'android': 'Android', 'webgl': 'WebGL', 'macos': 'StandaloneOSX', 'windows': 'StandaloneWindows64'}[platform]
        args = [
            '-runTests',
            '-buildTarget', build_target,
            '-testCategory', 'integration',
            '-testPlatform', build_target,
            '-testResults', nunit_abspath,
            '-nographics',
        ]
        if test_filters:
            args += ['-testFilter', ';'.join(test_filters)]
        split = platform in ('webgl', 'macos', 'windows') or (platform == 'ios' and target == 'simulator')
        if split:
            export_path = Path(project_path).resolve() / 'Build/DatadogIntegrationTests/PlayerWithTests'
            if export_path.exists():
                shutil.rmtree(export_path)
            export_path.parent.mkdir(parents=True, exist_ok=True)
            args += ['-buildPlayerPath', str(export_path.parent)]
        with TemporaryDirectory(prefix='datadog-integration-tests-') as settings_directory:
            settings: dict[str, str] = {}
            if platform == 'ios':
                settings['iOSTargetSDK'] = 'SimulatorSDK' if target == 'simulator' else 'DeviceSDK'
            elif platform == 'android' and android_architecture:
                log.info(f'Android test player architecture: {android_architecture}')
                settings['architecture'] = android_architecture
            if scripting_backend is not None:
                settings['scriptingBackend'] = scripting_backend
            if settings:
                settings_path = Path(settings_directory) / 'TestSettings.json'
                settings_path.write_text(json.dumps(settings))
                args += ['-testSettingsFile', str(settings_path)]
            exitcode = unity_install.run_batchmode(project_path, *args, log_path=log_abspath)
        if split:
            if exitcode != 0:
                log.error(f'Unity export exited with status code {exitcode}')
                return exitcode
            if platform == 'webgl':
                log.info('Unity export finished; running the test player in Chrome.')
                run_webgl_tests(export_path, nunit_abspath,
                                Path(log_abspath).with_name(junit_filename_noext + '-browser.log'))
            elif platform == 'windows':
                log.info('Unity export finished; running the Windows test player.')
                run_windows_tests(export_path, nunit_abspath,
                                  Path(log_abspath).with_name(junit_filename_noext + '-player.log'))
            elif platform == 'macos':
                log.info('Unity export finished; running the macOS test player.')
                run_macos_tests(export_path, nunit_abspath,
                                Path(log_abspath).with_name(junit_filename_noext + '-player.log'))
            else:
                log.info('Unity export finished; compiling and running the test player.')
                run_simulator_tests(export_path, nunit_abspath,
                                    Path(log_abspath).with_name(junit_filename_noext + '-native.log'))
        elif exitcode == 0:
            log.info('Tests finished successfully.')
        elif exitcode == 2:
            log.error('Tests failed.')
        else:
            log.error(f'Unity exited with status code {exitcode}')
            return exitcode

        # Verify that fresh test results have been written to disk
        if not os.path.isfile(nunit_abspath):
            raise RuntimeError(f'Unity failed to write test results to {nunit_abspath}')

        # Convert the intermediate NUnit results file to JUnit format, and parse them
        transform_nunit_to_junit(nunit_abspath, junit_abspath)
        log.info(f'JUnit results written to: {junit_abspath}')
        os.remove(nunit_abspath)
        test_results = JUnitXml.fromfile(junit_abspath)

        # Summarize JUnit results in the console
        num_skipped = 0
        num_passed = 0
        failed_cases: list[TestCase] = []
        for suite in test_results:
            for case in suite:
                if case.is_skipped:
                    num_skipped += 1
                    continue
                if case.is_passed:
                    num_passed += 1
                    continue
                failed_cases.append(case)

        # If any tests failed, print a basic summary and propagate Unity's exit
        # code: do not proceed to testing additional platforms
        if failed_cases or exitcode == 2:
            log.error(f'{len(failed_cases)} of {num_passed + len(failed_cases)} tests failed:')
            for case in failed_cases:
                log.error(f'❌ {case.name}')
            return 2

        log.info(f'✅ {num_passed} tests passed ({num_skipped} skipped).')

    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description='Run integration tests on the provided version of Unity and on the specified platform.')
    parser.add_argument('--unity-version', '-u', default=__default_test_project_unity_version__, help='The target version of Unity to build with; may be a partial specifier (e.g. "6000", "2023.3")')
    parser.add_argument('--project', '-p', default=__default_test_project_root__, help="Path to the root directory of the Unity project to load; defaults to 'samples/Demo Data' in this repo")
    parser.add_argument('--platform', choices=['ios', 'android', 'webgl', 'macos', 'windows'], required=True, help='The platform to build a test player for')
    parser.add_argument('--scripting-backend', choices=['Mono2x', 'IL2CPP', 'CoreCLR'],
                        help='Override the project scripting backend. Passed to Unity without platform or Editor version checks; omitted by default to use the project setting.')
    parser.add_argument('--android-architecture', choices=['ARMv7', 'ARM64', 'X86_64'], help='Override the Android test player architecture (default: use project settings)')
    parser.add_argument('--target', choices=['simulator', 'device'], default='simulator', help="Mobile platforms only: whether to run on an emulated or physical device. If set to 'simulator' (default), this script will run the required emulator automatically; if set to 'device', you must have a phone connected and ready for debugging.")
    parser.add_argument('--out-junit-path-pattern', '-o', default='integration-test-%(platform)s.xml', help='Path where JUnit-formatted results will be written, relative to working directory')
    parser.add_argument('-filter', dest='test_filters', type=parse_test_filters,
                        help='Comma-separated test names or patterns. Category remains integration.')
    args = parser.parse_args()
    if args.android_architecture and args.platform != 'android':
        parser.error('--android-architecture requires --platform android')

    def interrupted(signum: int, frame: FrameType | None) -> None:
        raise KeyboardInterrupt('Integration tests interrupted')

    signal.signal(signal.SIGTERM, interrupted)
    return integration_test(
        args.unity_version, args.project, args.platform, args.target,
        args.out_junit_path_pattern, args.test_filters,
        scripting_backend=args.scripting_backend,
        android_architecture=args.android_architecture,
    )
