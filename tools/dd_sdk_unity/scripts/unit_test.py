# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2025-Present Datadog, Inc.

"""
Runs the Unity SDK's unit tests.
"""
import argparse
import os
import sys
from pathlib import Path

from junitparser.junitparser import JUnitXml, TestCase

from dd_sdk_unity.scripts.common import TestMode, parse_test_filters
from dd_sdk_unity.scripts.common.apple.xcbeautify import run_with_xcbeautify
from dd_sdk_unity.scripts.common.log import init_logger
from dd_sdk_unity.scripts.common.unity import UnityCli, resolve_unity_install

__repo_root__ = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..'))

__default_test_project_root__ = os.path.join(__repo_root__, 'samples', 'Datadog Sample')
__default_test_project_unity_version__ = '2022'


def unit_test(version_prefix: str, project_path: str, platforms: list[TestMode], out_junit_path_pattern: str, test_filters: list[str] | None = None) -> int:
    """
    Prerequisites: Unity CLI must be on PATH, and the target Unity Editor must be
    installed. If no fixed license is installed locally, the Unity Licensing Client
    must be configured to obtain a floating license.
    """
    log = init_logger()

    # Require at least one valid platform
    if not platforms:
        raise ValueError('No test platforms specified')

    # Ensure that our output path has a 'platform' placeholder
    if r'%(platform)s' not in out_junit_path_pattern:
        root, ext = os.path.splitext(out_junit_path_pattern)
        out_junit_path_pattern = root + r'-%(platform)s' + ext

    # Check to see if we have the requisite Unity version installed
    unity_cli = UnityCli.require()
    unity_installs = unity_cli.list_installs()
    unity_install = resolve_unity_install(unity_installs, version_prefix)
    if not unity_install:
        raise RuntimeError(f'No Unity version matching {version_prefix} is installed')

    if sys.platform == 'darwin':
        swift_junit_abspath = os.path.abspath(out_junit_path_pattern % {'platform': 'swift'})
        os.makedirs(os.path.dirname(swift_junit_abspath), exist_ok=True)
        Path(swift_junit_abspath).unlink(missing_ok=True)
        log.info('Running native Swift unit tests with ThreadSanitizer...')
        swift_command = [
            'xcrun', 'swift', 'test',
            '--package-path', os.path.join(__repo_root__, 'tools', 'ios'),
            '--sanitize', 'thread',
            # SwiftPM writes XCTest xUnit reports through its parallel runner.
            '--parallel', '--num-workers', '1', '--disable-swift-testing',
            '--xunit-output', swift_junit_abspath,
        ]
        exitcode = run_with_xcbeautify(
            swift_command,
            env={**os.environ, 'TSAN_OPTIONS': 'halt_on_error=1'},
            preserve_unbeautified=True,
        )
        if exitcode:
            return exitcode
        if not os.path.isfile(swift_junit_abspath):
            raise RuntimeError(f'SwiftPM failed to write test results to {swift_junit_abspath}')
        log.info(f'JUnit results written to: {swift_junit_abspath}')

    for platform in platforms:
        # Compute paths to artifact files
        junit_abspath = os.path.abspath(out_junit_path_pattern % {'platform': platform.lower()})
        artifact_dir, junit_filename = os.path.split(junit_abspath)
        junit_filename_noext, _ = os.path.splitext(junit_filename)
        log_abspath = os.path.join(artifact_dir, junit_filename_noext + '.log')

        # Ensure that any stale artifacts from previous runs are cleaned up
        for abspath in [junit_abspath, log_abspath]:
            if os.path.isfile(abspath):
                log.info(f'Deleting old artifact: {abspath}')
                os.remove(abspath)

        log.info(f'Running {platform} unit tests for project {os.path.basename(project_path)} in Unity {unity_install.version}...')
        os.makedirs(artifact_dir, exist_ok=True)
        exitcode = unity_cli.run_tests(
            unity_install.version, project_path, platform, junit_abspath, log_abspath,
            '-testCategory', '!integration', test_filters=test_filters,
        )
        if exitcode == 0:
            log.info('Tests finished successfully.')
        elif exitcode == 8:
            log.error('Tests failed.')
        else:
            log.error(f'Unity CLI test exited with status code {exitcode}.')
            return exitcode

        # Verify that fresh test results have been written to disk
        if not os.path.isfile(junit_abspath):
            raise RuntimeError(f'Unity failed to write test results to {junit_abspath}')

        log.info(f'JUnit results written to: {junit_abspath}')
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
        if failed_cases or exitcode == 8:
            log.error(f'{len(failed_cases)} of {num_passed + len(failed_cases)} tests failed:')
            for case in failed_cases:
                log.error(f'❌ {case.name}')
            return 8

        log.info(f'✅ {num_passed} tests passed ({num_skipped} skipped).')

    log.info('Unit tests completed OK.')
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description='Runs the Unity SDK\'s Unit Test suite against the given version of Unity running the specified project')
    parser.add_argument('--unity-version', '-u', default=__default_test_project_unity_version__, help='The target version of Unity to build with; may be a partial specifier (e.g. "6000", "2023.3")')
    parser.add_argument('--project', '-p', default=__default_test_project_root__, help="Path to the root directory of the Unity project to load; defaults to 'samples/Datadog Sample' in this repo")
    parser.add_argument('--platform', dest='platforms', action='append', choices=['EditMode', 'PlayMode'], help='Test modes to run; defaults to EditMode and PlayMode')
    parser.add_argument('--out-junit-path-pattern', '-o', default='unit-test-%(platform)s.xml', help='Path where JUnit-formatted results will be written, relative to working directory')
    parser.add_argument('-filter', dest='test_filters', type=parse_test_filters,
                        help='Comma-separated test names or patterns. Integration tests remain excluded.')
    args = parser.parse_args()

    return unit_test(args.unity_version, args.project, args.platforms or ['EditMode', 'PlayMode'], args.out_junit_path_pattern, args.test_filters)
