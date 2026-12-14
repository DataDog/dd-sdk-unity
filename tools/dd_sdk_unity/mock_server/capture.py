# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

"""Opt-in request evidence, independent of the mock server's inspection parsers."""

import base64
import datetime
import gzip
import hashlib
import json
import os
import threading
import time
import zlib
from dataclasses import dataclass
from pathlib import Path
from typing import Any

from flask import Request

from dd_sdk_unity.mock_server.schemas.rum import decode_rum_events

_journal_lock = threading.Lock()


def _write_json(path: Path, value: Any) -> None:
    path.write_text(json.dumps(value, indent=2) + '\n', encoding='utf-8')


@dataclass
class RequestCapture:
    directory: Path
    started: float
    content_encoding: str | None
    is_rum: bool
    completed: bool = False

    def complete(self, status_code: int, error: BaseException | None = None) -> None:
        _write_json(self.directory / 'response.json', {
            'completed_at': datetime.datetime.now(datetime.UTC).isoformat(),
            'duration_seconds': time.monotonic() - self.started,
            'status_code': status_code,
            'status_source': 'unhandled_exception' if error else 'response',
            'request_error': f'{type(error).__name__}: {error}' if error else None,
        })
        self.completed = True
        data = (self.directory / 'body.bin').read_bytes()
        stage = 'content_encoding'
        try:
            encoding = (self.content_encoding or 'identity').strip().lower()
            if encoding == 'gzip':
                data = gzip.decompress(data)
            elif encoding == 'deflate':
                data = zlib.decompress(data)
            elif encoding != 'identity':
                raise ValueError(f'Unsupported Content-Encoding: {encoding}')
            stage = 'utf8'
            text = data.decode('utf-8')
            (self.directory / 'decoded.txt').write_text(text, encoding='utf-8')
            if self.is_rum:
                stage = 'rum_events'
                _write_json(self.directory / 'events.json', decode_rum_events(text))
        except (ValueError, OSError, EOFError, zlib.error) as decoding_error:
            _write_json(self.directory / 'decoding.json', {
                'status': 'failed',
                'stage': stage,
                'error_type': type(decoding_error).__name__,
                'error': str(decoding_error),
            })
        else:
            _write_json(self.directory / 'decoding.json', {'status': 'decoded'})


def begin_capture(request: Request) -> RequestCapture | None:
    configured_directory = os.environ.get('DD_UNITY_CAPTURE_DIRECTORY')
    if not configured_directory:
        return None

    started = time.monotonic()
    received_at = datetime.datetime.now(datetime.UTC).isoformat()
    root = Path(configured_directory)
    with _journal_lock:
        root.mkdir(parents=True, exist_ok=True)
        sequence = max((int(p.name) for p in root.iterdir() if p.name.isdecimal()), default=0) + 1
        while True:
            directory = root / f'{sequence:06d}'
            try:
                directory.mkdir()
                break
            except FileExistsError:
                sequence += 1

    # Save bytes before any inspection or decompression can fail.
    data = request.get_data()
    (directory / 'body.bin').write_bytes(data)
    _write_json(directory / 'request.json', {
        'sequence': sequence,
        'received_at': received_at,
        'method': request.method,
        'path': request.path,
        'query_string': request.query_string.decode('utf-8', errors='replace'),
        'query_string_base64': base64.b64encode(request.query_string).decode('ascii'),
        'raw_uri': request.environ.get('RAW_URI', request.environ.get('REQUEST_URI')),
        'headers': list(request.headers),
        'content_type': request.content_type,
        'content_encoding': request.content_encoding,
        'body_size': len(data),
        'body_sha256': hashlib.sha256(data).hexdigest(),
    })
    return RequestCapture(
        directory, started, request.content_encoding,
        request.method == 'POST' and request.path.startswith('/api/v2/rum'),
    )
