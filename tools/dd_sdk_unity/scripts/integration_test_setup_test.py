# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

import json
import socket
import sys
import time
from pathlib import Path
from types import SimpleNamespace

import psutil
import pytest

from dd_sdk_unity.scripts import integration_test_setup as setup
from dd_sdk_unity.scripts.common.inet_addr import get_reachable_inet_addr

# Exercise real process/HTTP lifetimes without installing Flask or cloning schemas.
SERVER = """
import argparse, json, os
from http.server import BaseHTTPRequestHandler, HTTPServer
parser = argparse.ArgumentParser()
parser.add_argument('--addr')
parser.add_argument('--port', type=int)
args = parser.parse_args()
class Handler(BaseHTTPRequestHandler):
    def do_GET(self):
        self.send_response(200)
        self.end_headers()
    def log_message(self, *args): pass
HTTPServer((args.addr, args.port), Handler).serve_forever()
"""


@pytest.fixture
def environment(tmp_path, monkeypatch):
    server = tmp_path / 'server'
    server.mkdir()
    (server / 'app.py').write_text(SERVER)
    package = server / 'dd_sdk_unity'
    package.mkdir()
    (package / '__init__.py').touch()
    mock_server = package / 'mock_server'
    mock_server.mkdir()
    (mock_server / '__main__.py').write_text('import app\n')
    monkeypatch.setattr(setup, '__mock_server_root__', str(server))
    monkeypatch.setattr(setup, 'get_reachable_inet_addr', lambda: '127.0.0.1')
    return setup.IntegrationTestEnvironment(tmp_path / 'Sample Project')


@pytest.fixture
def port():
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        return sock.getsockname()[1]


def test_unused_local_port_is_not_healthy(port):
    assert setup.server_health(f'http://127.0.0.1:{port}') is None


def test_started_server_is_recorded_and_stopped(environment, port):
    process = environment.start(port=port)
    try:
        assert environment._read_state() == {
            'pid': process.pid, 'create_time': process.create_time(),
            'port': port,
        }
        assert setup.server_health(environment.endpoint) is True
    finally:
        environment.stop(process)
    assert process.poll() is not None
    assert setup.server_health(environment.endpoint) is None
    assert not environment.state_path.exists()
    environment.stop()


def test_commands_return_json_without_process_details(environment, port, monkeypatch, capsys):
    start = setup.IntegrationTestEnvironment.start
    monkeypatch.setattr(setup.IntegrationTestEnvironment, 'start',
                        lambda self: start(self, port=port))

    def run(action):
        monkeypatch.setattr(sys, 'argv', [
            'dd-unity-integration-test-setup', action, '--project',
            str(environment.directory.parent.parent),
        ])
        setup.main()
        return capsys.readouterr()

    try:
        for action, diagnostic in [('start', 'ready'), ('status', ''), ('start', 'reused')]:
            output = run(action)
            assert json.loads(output.out) == {'endpoint': f'http://127.0.0.1:{port}'}
            if diagnostic:
                assert diagnostic in output.err
            else:
                assert output.err == ''
        output = run('stop')
        assert output.out == ''
        assert not environment.state_path.exists()
        assert setup.server_health(f'http://127.0.0.1:{port}') is None
    finally:
        environment.stop()


@pytest.mark.parametrize('stale_state', [False, True])
def test_status_requires_a_running_server(environment, monkeypatch, capsys, stale_state):
    if stale_state:
        environment.directory.mkdir(parents=True)
        environment._write_state({'pid': 0, 'port': 5100})
    monkeypatch.setattr(sys, 'argv', [
        'dd-unity-integration-test-setup', 'status', '--project',
        str(environment.directory.parent.parent),
    ])
    with pytest.raises(RuntimeError, match='not running'):
        setup.main()
    assert capsys.readouterr().out == ''


def test_runs_use_lan_address(environment, port, monkeypatch):
    lookups = []
    def lan_address():
        lookups.append(True)
        return '127.0.0.1'
    monkeypatch.setattr(setup, 'get_reachable_inet_addr', lan_address)
    process = environment.start(port=port)
    try:
        assert lookups == [True]
        assert environment.endpoint == f'http://127.0.0.1:{port}'
    finally:
        environment.stop(process)


@pytest.mark.parametrize('probe_error', [setup.URLError(TimeoutError('starting')), TimeoutError('starting')])
def test_health_timeout_reports_server_not_ready(monkeypatch, probe_error):
    from unittest.mock import Mock

    opener = Mock()
    opener.open.side_effect = probe_error
    monkeypatch.setattr(setup, 'build_opener', Mock(return_value=opener))
    assert setup.server_health('http://127.0.0.1:5100') is None


def test_reused_server_resolves_current_lan_without_http_or_new_process(environment, port, monkeypatch):
    process = environment.start(port=port)
    state = environment._read_state()
    try:
        helper = setup.IntegrationTestEnvironment(environment.directory.parent.parent)
        monkeypatch.setattr(setup, 'server_health', lambda *args, **kwargs: pytest.fail('A live PID must return directly'))
        monkeypatch.setattr(setup.psutil, 'Popen', lambda *args, **kwargs: pytest.fail('A live PID must not start another process'))
        monkeypatch.setattr(setup, 'get_reachable_inet_addr', lambda: '192.0.2.2')
        assert helper.start() is None
        assert helper.endpoint == f'http://192.0.2.2:{port}'
        monkeypatch.setattr(setup, 'get_reachable_inet_addr', lambda: '192.0.2.3')
        assert helper.status() == f'http://192.0.2.3:{port}'
        assert helper._read_state() == state
    finally:
        environment.stop(process)


def test_server_accepts_loopback_and_lan_connections(environment, port, monkeypatch):
    lan_address = get_reachable_inet_addr()
    if not lan_address:
        pytest.skip('No LAN interface is available')
    monkeypatch.setattr(setup, 'get_reachable_inet_addr', lambda: lan_address)
    process = environment.start(port=port)
    try:
        assert setup.server_health(environment.endpoint) is True
        assert setup.server_health(f'http://127.0.0.1:{port}') is True
    finally:
        environment.stop(process)


def test_missing_lan_address_leaves_running_server_untouched(environment, port, monkeypatch):
    process = environment.start(port=port)
    state = environment._read_state()
    monkeypatch.setattr(setup, 'get_reachable_inet_addr', lambda: None)
    try:
        with pytest.raises(RuntimeError, match='reachable LAN address'):
            environment.start()
        with pytest.raises(RuntimeError, match='reachable LAN address'):
            environment.status()
        assert environment._read_state() == state
        assert setup.process_is_running(state)
    finally:
        environment.stop(process)


def test_cleanup_can_read_state_in_a_fresh_helper(environment, port):
    process = environment.start(port=port)
    try:
        setup.IntegrationTestEnvironment(environment.directory.parent.parent).stop()
        process.wait(timeout=5)
        assert not environment.state_path.exists()
    finally:
        environment.stop(process)


def test_process_start_failure_leaves_no_state(environment, port, monkeypatch):
    def fail(*args, **kwargs):
        raise OSError('process start failed')
    monkeypatch.setattr(setup.psutil, 'Popen', fail)
    with pytest.raises(OSError, match='process start failed'):
        environment.start(port=port)
    assert not environment.state_path.exists()


def test_startup_failure_cleans_state(environment, port):
    (Path(setup.__mock_server_root__) / 'app.py').write_text('raise SystemExit(1)')
    with pytest.raises(RuntimeError, match='Mock server exited'):
        environment.start(port=port)
    assert not environment.state_path.exists()


def test_server_cleanup_leaves_settings_backup_untouched(environment, port):
    project = environment.directory.parent.parent
    settings = project / 'Assets/Resources/DatadogSettings.asset'
    backup = environment.directory / 'DatadogSettings.original'
    settings.parent.mkdir(parents=True)
    backup.parent.mkdir(parents=True)
    settings.write_bytes(b'original settings')
    backup.write_bytes(b'original snapshot')
    process = environment.start(port=port)
    environment.stop(process)
    assert settings.read_bytes() == b'original settings'
    assert backup.read_bytes() == b'original snapshot'


def test_dead_pid_starts_a_new_server(environment, port):
    process = environment.start(port=port)
    process.terminate()
    process.wait(timeout=5)
    replacement = environment.start(port=port)
    try:
        assert replacement is not None
        assert environment._read_state()['pid'] == replacement.pid
    finally:
        environment.stop(replacement)


def test_cleanup_removes_dead_pid_state(environment, port):
    process = environment.start(port=port)
    process.terminate()
    process.wait(timeout=5)
    environment.stop()
    assert not environment.state_path.exists()


def test_cleanup_stops_owned_child_processes(environment, port):
    # Schema refresh can start Git children before the server is ready.
    parent = "import subprocess, sys\nchild = subprocess.Popen([sys.executable, '-c', " + repr(SERVER) + ", *sys.argv[1:]])\nchild.wait()\n"
    (Path(setup.__mock_server_root__) / 'app.py').write_text(parent)
    process = environment.start(port=port)
    try:
        assert setup.server_health(environment.endpoint) is True
        assert environment._read_state()['pid'] == process.pid
    finally:
        environment.stop(process)
    deadline = time.monotonic() + 5
    while setup.server_health(environment.endpoint) is not None:
        assert time.monotonic() < deadline, 'serving child survived cleanup'
        time.sleep(0.05)
    assert not environment.state_path.exists()


@pytest.mark.parametrize('action', ['start', 'stop'])
def test_stale_identity_does_not_signal_an_unrelated_process(environment, port, action):
    unrelated = psutil.Popen([sys.executable, '-c', 'import time; time.sleep(60)'], start_new_session=True)
    environment.directory.mkdir(parents=True)
    environment._write_state({'pid': unrelated.pid, 'create_time': unrelated.create_time() + 1,
                              'port': port})
    replacement = None
    try:
        if action == 'start':
            replacement = environment.start(port=port)
            assert replacement is not None
        else:
            environment.stop()
            assert not environment.state_path.exists()
        assert unrelated.poll() is None
    finally:
        if replacement is not None:
            environment.stop(replacement)
        unrelated.terminate()
        unrelated.wait(timeout=5)


def wait_for_zombie(process):
    deadline = time.monotonic() + 5
    while process.status() != psutil.STATUS_ZOMBIE:
        assert time.monotonic() < deadline, 'child did not exit'
        time.sleep(0.01)


def test_unreaped_zombie_starts_a_replacement(environment, port):
    process = environment.start(port=port)
    replacement = None
    try:
        process.terminate()
        wait_for_zombie(process)
        assert not setup.process_is_running(environment._read_state())
        replacement = environment.start(port=port)
        assert replacement is not None
        assert replacement.pid != process.pid
    finally:
        process.wait(timeout=5)
        if replacement is not None:
            environment.stop(replacement)


def test_fresh_cleanup_waits_for_delayed_shutdown(environment, port):
    delayed = SERVER.replace('HTTPServer((args.addr, args.port), Handler).serve_forever()', '''
import signal, time
stop_at = None
def stop(*args):
    global stop_at
    stop_at = time.monotonic() + 0.3
signal.signal(signal.SIGTERM, stop)
server = HTTPServer((args.addr, args.port), Handler)
server.timeout = 0.05
while stop_at is None or time.monotonic() < stop_at:
    server.handle_request()
server.server_close()
''')
    (Path(setup.__mock_server_root__) / 'app.py').write_text(delayed)
    process = environment.start(port=port)
    replacement = None
    try:
        helper = setup.IntegrationTestEnvironment(environment.directory.parent.parent)
        helper.stop()
        assert setup.server_health(environment.endpoint) is None
        replacement = helper.start(port=port)
        assert replacement is not None
    finally:
        process.wait(timeout=5)
        if replacement is not None:
            helper.stop(replacement)


def test_cleanup_escalates_when_term_is_ignored(environment, port, monkeypatch):
    server = SERVER.replace('import argparse, json, os',
                            'import argparse, json, os, signal\nsignal.signal(signal.SIGTERM, signal.SIG_IGN)')
    (Path(setup.__mock_server_root__) / 'app.py').write_text(server)
    monkeypatch.setattr(setup, 'STOP_TIMEOUT', 0.2)
    process = environment.start(port=port)
    try:
        setup.IntegrationTestEnvironment(environment.directory.parent.parent).stop()
        assert setup.server_health(environment.endpoint) is None
        assert not environment.state_path.exists()
    finally:
        process.wait(timeout=5)


def test_permission_failure_retains_state(environment, port, monkeypatch):
    process = environment.start(port=port)
    state = environment._read_state()
    try:
        with monkeypatch.context() as patch:
            def denied(*args):
                raise PermissionError('Cannot signal server')
            patch.setattr(setup.os, 'killpg', denied)
            with pytest.raises(PermissionError):
                environment.stop()
            assert environment._read_state() == state
            assert process.poll() is None
    finally:
        environment.stop(process)


def test_legacy_record_is_discarded_without_signaling(environment, port):
    process = environment.start(port=port)
    state = environment._read_state()
    del state['create_time']
    environment._write_state(state)
    try:
        environment.stop()
        assert process.poll() is None
        assert not environment.state_path.exists()
    finally:
        environment.stop(process)


@pytest.mark.parametrize('with_child', [False, True])
def test_windows_server_start_reuse_and_cleanup(environment, port, monkeypatch, with_child):
    if with_child:
        parent = ("import subprocess, sys\nchild = subprocess.Popen([sys.executable, '-c', "
                  + repr(SERVER) + ", *sys.argv[1:]])\nchild.wait()\n")
        (Path(setup.__mock_server_root__) / 'app.py').write_text(parent)
    # Use the Windows lifecycle with real processes; Unix group APIs must never be called.
    monkeypatch.setattr(setup, 'sys', SimpleNamespace(
        platform='win32', executable=sys.executable, stderr=sys.stderr))
    process = environment.start(port=port)
    children = process.children(recursive=True)
    try:
        assert environment.start(port=port) is None
        assert environment.status() == f'http://127.0.0.1:{port}'
        assert bool(children) == with_child
        setup.IntegrationTestEnvironment(environment.directory.parent.parent).stop()
        process.wait(timeout=5)
        assert setup.server_health(environment.endpoint) is None
        assert not environment.state_path.exists()
        assert all(not setup._is_live(child) for child in children)
    finally:
        environment.stop(process)


@pytest.mark.parametrize('failure', ['permission', 'timeout'])
def test_windows_cleanup_failure_retains_state(environment, port, monkeypatch, failure):
    process = environment.start(port=port)
    state = environment._read_state()
    try:
        with monkeypatch.context() as patch:
            patch.setattr(setup, 'sys', SimpleNamespace(platform='win32'))
            if failure == 'permission':
                def denied(*args):
                    raise psutil.AccessDenied(process.pid)
                patch.setattr(setup.psutil.Process, 'terminate', denied)
                error = psutil.AccessDenied
            else:
                patch.setattr(setup.psutil.Process, 'terminate', lambda *args: None)
                patch.setattr(setup.psutil, 'wait_procs', lambda *args, **kwargs: ([], [process]))
                error = RuntimeError
            with pytest.raises(error):
                environment.stop()
            assert environment._read_state() == state
            assert process.poll() is None
    finally:
        environment.stop(process)
