# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

"""Regression checks for proxy handling during player integration tests."""

import os
from unittest.mock import Mock
from urllib.request import proxy_bypass

import pytest

from dd_sdk_unity.scripts import integration_test as runner


@pytest.mark.parametrize('original', [
    {},
    {'NO_PROXY': 'localhost,.example.test'},
    {'no_proxy': '127.0.0.1'},
    {'NO_PROXY': '.example.test', 'no_proxy': 'localhost'},
    {'NO_PROXY': '*'},
])
@pytest.mark.parametrize('fail', [False, True], ids=['success', 'failure'])
def test_mock_intake_bypasses_proxy_and_restores_environment(monkeypatch, original, fail):
    for key in ('NO_PROXY', 'no_proxy'):
        monkeypatch.delenv(key, raising=False)
    for key, value in original.items():
        monkeypatch.setenv(key, value)
    monkeypatch.setenv('http_proxy', 'http://proxy.invalid:3128')
    environment = Mock(endpoint='http://192.0.2.10:5100')
    monkeypatch.setattr(runner, 'IntegrationTestEnvironment', Mock(return_value=environment))

    def run():
        with runner._integration_test_env('project', 'linux', 'simulator'):
            assert proxy_bypass('192.0.2.10')
            if '*' in original.values():
                assert proxy_bypass('any.example')
            assert os.environ['http_proxy'] == 'http://proxy.invalid:3128'
            for host, exclusion in [('localhost', 'localhost'), ('127.0.0.1', '127.0.0.1'),
                                    ('api.example.test', '.example.test')]:
                if any(exclusion in value.split(',') for value in original.values()):
                    assert proxy_bypass(host)
            if '*' not in original.values():
                assert not proxy_bypass('outside.invalid')
            if fail:
                raise RuntimeError('Player failed')

    if fail:
        with pytest.raises(RuntimeError, match='Player failed'):
            run()
    else:
        run()

    assert {key: os.environ[key] for key in ('NO_PROXY', 'no_proxy') if key in os.environ} == original
    environment.stop.assert_called_once_with(environment.start.return_value)
