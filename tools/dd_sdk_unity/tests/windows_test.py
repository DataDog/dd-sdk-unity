# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

import json
import sys
import xml.etree.ElementTree as ET
from contextlib import nullcontext
from unittest.mock import Mock

import psutil
import pytest

from dd_sdk_unity.scripts import integration_test as runner
from dd_sdk_unity.scripts.common import native_player
from dd_sdk_unity.scripts.common.log import init_logger
from dd_sdk_unity.scripts.common.unity.install import UnityInstall, UnityVersion
from dd_sdk_unity.tests import windows


@pytest.mark.parametrize('failed', [False, True])
def test_windows_export_launch_and_results(tmp_path, monkeypatch, failed):
    project = tmp_path / 'Sample Project'
    export = project / 'Build/DatadogIntegrationTests/PlayerWithTests'
    export.mkdir(parents=True)
    stale = export / 'stale.exe'
    stale.touch()
    result = 'Failed' if failed else 'Passed'
    failure = '<failure><message>failed</message></failure>' if failed else ''
    xml = (f'<test-suite type="TestSuite" name="Windows" failed="{int(failed)}" '
           f'skipped="0" duration="0"><test-case name="Example" result="{result}" '
           f'duration="0">{failure}</test-case></test-suite>')
    editor = Mock(spec=UnityInstall)
    editor.version = UnityVersion.parse('2022.3.1f1')
    cli = Mock()
    cli.list_installs.return_value = [editor]
    monkeypatch.setattr(runner.UnityCli, 'require', lambda: cli)
    monkeypatch.setattr(runner, '_integration_test_env', lambda *args: nullcontext())

    def build(project_path, *args, log_path):
        assert project_path == str(project)
        assert not stale.exists()
        assert args[args.index('-buildTarget') + 1] == 'StandaloneWindows64'
        assert args[args.index('-testPlatform') + 1] == 'StandaloneWindows64'
        assert args[args.index('-testCategory') + 1] == 'integration'
        assert args[args.index('-testFilter') + 1] == 'Example'
        assert args[args.index('-buildPlayerPath') + 1] == str(export.parent)
        export.mkdir()
        (export / 'PlayerWithTests.exe').touch()
        return 0

    def launch(command, result_path, nunit_path, log_path):
        assert command == [str(export / 'PlayerWithTests.exe'), '-batchmode', '-nographics',
                           '-logFile', '-']
        assert log_path == tmp_path / 'integration-windows-player.log'
        # Exercise result transport with a real child process in place of the Windows binary.
        script = ('import os, pathlib; '
                  'pathlib.Path(os.environ["DATADOG_TEST_RESULTS_PATH"]).write_text('
                  + repr(xml) + ')')
        native_player.run_native_player([sys.executable, '-c', script], result_path,
                                        nunit_path, log_path)

    editor.run_batchmode.side_effect = build
    monkeypatch.setattr(windows, 'run_native_player', launch)
    status = runner.integration_test('2022', str(project), 'windows', 'simulator',
                                     str(tmp_path / 'integration.xml'), ['Example'])
    assert status == (2 if failed else 0)
    junit = ET.parse(tmp_path / 'integration-windows.xml').getroot()
    case = junit.find('.//testcase')
    assert case is not None
    assert case.attrib['name'] == 'Example'
    assert (junit.find('.//failure') is not None) == failed
    assert not (tmp_path / 'nunit-integration-windows.xml').exists()


def test_windows_missing_executable_does_not_launch(tmp_path, monkeypatch):
    launch = Mock()
    monkeypatch.setattr(windows, 'run_native_player', launch)
    with pytest.raises(RuntimeError, match='Windows test player not found'):
        windows.run_windows_tests(tmp_path, str(tmp_path / 'nunit.xml'), tmp_path / 'player.log')
    launch.assert_not_called()


def test_windows_export_failure_does_not_launch(tmp_path, monkeypatch):
    editor = Mock(spec=UnityInstall)
    editor.version = UnityVersion.parse('2022.3.1f1')
    editor.run_batchmode.return_value = 198
    cli = Mock()
    cli.list_installs.return_value = [editor]
    launch = Mock()
    monkeypatch.setattr(runner.UnityCli, 'require', lambda: cli)
    monkeypatch.setattr(runner, '_integration_test_env', lambda *args: nullcontext())
    monkeypatch.setattr(runner, 'run_windows_tests', launch)
    assert runner.integration_test('2022', str(tmp_path), 'windows', 'simulator',
                                   str(tmp_path / 'integration.xml')) == 198
    launch.assert_not_called()


def test_windows_cli_selects_platform(monkeypatch):
    run = Mock(return_value=0)
    monkeypatch.setattr(runner, 'integration_test', run)
    monkeypatch.setattr(sys, 'argv', ['dd-unity-integration-test', '--platform', 'windows'])
    assert runner.main() == 0
    assert run.call_args.args[2] == 'windows'


@pytest.mark.parametrize('stale_result', [False, True])
def test_player_exit_without_fresh_results_is_an_error(tmp_path, stale_result):
    init_logger()
    result = tmp_path / 'results.xml'
    if stale_result:
        result.write_text('<test-suite/>')
    with pytest.raises(RuntimeError, match='before writing NUnit XML'):
        native_player.run_native_player([sys.executable, '-c', 'pass'], result,
                                        tmp_path / 'nunit.xml', tmp_path / 'player.log')
    assert not result.exists()
    assert not (tmp_path / 'nunit.xml').exists()


def test_hung_player_is_stopped_on_timeout(tmp_path, monkeypatch):
    init_logger()
    pid_path = tmp_path / 'pid.json'
    script = ('import json, os, pathlib, time; pathlib.Path('
              + repr(str(pid_path)) + ').write_text(json.dumps(os.getpid())); time.sleep(60)')
    monkeypatch.setattr(native_player, 'PLAYER_RESULTS_TIMEOUT', 0.5)
    with pytest.raises(RuntimeError, match='did not write NUnit results'):
        native_player.run_native_player([sys.executable, '-c', script], tmp_path / 'results.xml',
                                        tmp_path / 'nunit.xml', tmp_path / 'player.log')
    assert not psutil.pid_exists(json.loads(pid_path.read_text()))
