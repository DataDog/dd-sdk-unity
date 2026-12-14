# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

import base64
import gzip
import hashlib
import json
import zlib
from pathlib import Path

import pytest

from dd_sdk_unity.mock_server.app import app, configured_responses, endpoints
from dd_sdk_unity.mock_server.schemas.rum import RUMSchema


@pytest.fixture(autouse=True)
def reset_server(monkeypatch):
    monkeypatch.delenv('DD_UNITY_CAPTURE_DIRECTORY', raising=False)
    monkeypatch.setitem(app.config, 'TESTING', True)
    endpoints.clear()
    configured_responses.clear()
    yield
    endpoints.clear()
    configured_responses.clear()


def read_json(path: Path):
    return json.loads(path.read_text(encoding='utf-8'))


@pytest.mark.parametrize('encoding', ['gzip', 'deflate'])
@pytest.mark.parametrize('envelope', ['array', 'ndjson'])
def test_compressed_rum_preserves_bytes_and_inspection(tmp_path, monkeypatch, encoding, envelope):
    monkeypatch.setenv('DD_UNITY_CAPTURE_DIRECTORY', str(tmp_path))
    events = [{'type': 'error', 'error': {'stack': 'frame 1\nframe 2'}}, {'type': 'view'}]
    text = json.dumps(events, indent=2) if envelope == 'array' else '\n'.join(
        json.dumps(event) for event in events
    ) + '\n'
    raw = gzip.compress(text.encode()) if encoding == 'gzip' else zlib.compress(text.encode())
    response = app.test_client().post('/api/v2/rum?marker=first%20run', data=raw, headers={
        'Content-Encoding': encoding, 'Content-Type': 'application/json', 'X-Test-Marker': 'capture',
    })

    assert response.status_code == 202
    capture = tmp_path / '000001'
    assert (capture / 'body.bin').read_bytes() == raw
    assert (capture / 'decoded.txt').read_text() == text
    assert read_json(capture / 'events.json') == events
    assert read_json(capture / 'decoding.json') == {'status': 'decoded'}
    metadata = read_json(capture / 'request.json')
    assert metadata['body_sha256'] == hashlib.sha256(raw).hexdigest()
    assert metadata['body_size'] == len(raw)
    assert metadata['method'] == 'POST'
    assert metadata['path'] == '/api/v2/rum'
    assert metadata['query_string'] == 'marker=first%20run'
    assert base64.b64decode(metadata['query_string_base64']) == b'marker=first%20run'
    assert ['X-Test-Marker', 'capture'] in metadata['headers']
    assert metadata['content_encoding'] == encoding
    assert metadata['received_at'].endswith('+00:00')
    result = read_json(capture / 'response.json')
    assert result['status_code'] == 202
    assert result['status_source'] == 'response'
    schema = next(schema for schema in endpoints[0].requests[0].schemas
                  if isinstance(schema, RUMSchema))
    assert schema.event_jsons == events


def test_binary_attachment_and_non_json_are_retained(tmp_path, monkeypatch):
    monkeypatch.setenv('DD_UNITY_CAPTURE_DIRECTORY', str(tmp_path))
    client = app.test_client()
    binary = b'\x00\xff\xfeMDMP\x80\r\n'
    assert client.post('/crash', data=binary, content_type='application/octet-stream').status_code == 202
    assert (tmp_path / '000001/body.bin').read_bytes() == binary
    decoding = read_json(tmp_path / '000001/decoding.json')
    assert decoding['status'] == 'failed'
    assert decoding['stage'] == 'utf8'
    assert not (tmp_path / '000001/decoded.txt').exists()
    assert client.post('/diagnostic', data=b'plain text').status_code == 202
    assert (tmp_path / '000002/body.bin').read_bytes() == b'plain text'
    assert (tmp_path / '000002/decoded.txt').read_text() == 'plain text'
    assert read_json(tmp_path / '000002/request.json')['sequence'] == 2


@pytest.mark.parametrize('raw,headers,stage', [
    (b'not json', {}, 'rum_events'),
    (b'not gzip', {'Content-Encoding': 'gzip'}, 'content_encoding'),
])
def test_parsing_failure_keeps_raw_and_error_metadata(tmp_path, monkeypatch, raw, headers, stage):
    monkeypatch.setenv('DD_UNITY_CAPTURE_DIRECTORY', str(tmp_path))
    with pytest.raises((ValueError, OSError)):
        app.test_client().post('/api/v2/rum', data=raw, headers=headers)
    capture = tmp_path / '000001'
    assert (capture / 'body.bin').read_bytes() == raw
    assert read_json(capture / 'response.json')['status_source'] == 'unhandled_exception'
    assert read_json(capture / 'response.json')['status_code'] == 500
    decoding = read_json(capture / 'decoding.json')
    assert decoding['status'] == 'failed'
    assert decoding['stage'] == stage


def test_response_status_order_and_reset_do_not_overwrite_journal(tmp_path, monkeypatch):
    monkeypatch.setenv('DD_UNITY_CAPTURE_DIRECTORY', str(tmp_path))
    client = app.test_client()
    client.get('/_healthcheck')
    client.post('/configure_response', json={'path': '/retry', 'body': 'retry', 'status': 429})
    assert client.post('/retry', data=b'first').status_code == 429
    client.get('/reset')
    assert client.get('/retry?next=1').status_code == 202
    assert sorted(path.name for path in tmp_path.iterdir()) == ['000001', '000002']
    assert read_json(tmp_path / '000001/response.json')['status_code'] == 429
    assert (tmp_path / '000001/body.bin').read_bytes() == b'first'
    assert read_json(tmp_path / '000002/request.json')['method'] == 'GET'
    assert read_json(tmp_path / '000002/request.json')['sequence'] == 2


def test_disabled_capture_keeps_normal_request_history(tmp_path, monkeypatch):
    monkeypatch.chdir(tmp_path)
    assert app.test_client().post('/api/v2/rum', data=b'{"type":"error"}').status_code == 202
    assert len(endpoints) == 1
    assert list(tmp_path.iterdir()) == []
