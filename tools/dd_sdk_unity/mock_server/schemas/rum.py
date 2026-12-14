# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2019-2020 Datadog, Inc.

import gzip
import json
import zlib
from typing import Any, TypedDict, override

from flask import Request

from dd_sdk_unity.mock_server.schemas.schema import Schema
from dd_sdk_unity.mock_server.templates.components.card import Card, CardTab
from dd_sdk_unity.mock_server.templates.components.stat import Stat
from dd_sdk_unity.mock_server.validation.validation import validate_event


class _RumSchemaJson(TypedDict):
    headers: list[str]
    data: str
    decompressed_data: str


def decode_rum_events(data: str) -> list[dict[str, Any]]:
    """Read the array and newline-delimited envelopes used by the native SDKs."""
    if data.lstrip().startswith('['):
        events = json.loads(data)
    else:
        events = [json.loads(line) for line in data.splitlines() if line.strip()]
    if not isinstance(events, list) or any(not isinstance(event, dict) for event in events):
        raise ValueError('RUM events must be JSON objects')
    return events


class RUMSchema(Schema):
    name = 'rum'
    pretty_name = 'RUM'
    is_known = True
    endpoint_template = 'rum/endpoint.html'
    request_template = 'rum/request.html'

    # RUM-specific:
    stats: list[Stat]
    event_jsons: list[dict[str, Any]]

    def __init__(self, request: Request) -> None:
        self.headers = [f'{name}: {value}' for name, value in request.headers]
        self.data_as_text = request.get_data(as_text=True)

        content_encoding = request.headers.get('Content-Encoding', None)
        if content_encoding == 'deflate':
            self.decompressed_data = zlib.decompress(request.get_data()).decode('utf-8')
        elif content_encoding == 'gzip':
            self.decompressed_data = gzip.decompress(request.get_data()).decode('utf-8')
        else:
            self.decompressed_data = request.get_data().decode('utf-8')

        self.event_jsons = decode_rum_events(self.decompressed_data)
        self.stats = [
            Stat(title='number of events', value=f'{len(self.event_jsons)}')
        ]

    def body_views_card(self) -> Card:
        return Card(
            title='View as:',
            tabs=[
                self.events_data(),
                self.events_metadata(),
            ]
        )

    def events_data(self) -> CardTab:
        obj = {
            'events': [],
            'dd_events': json.dumps(self.event_jsons),
        }

        for event in self.event_jsons:
            vd = validate_event(
                event=event,
                schema_path=(
                    '.schemas/schemas/telemetry-events-schema.json'
                    if event.get('type') == 'telemetry'
                    else '.schemas/schemas/rum-events-schema.json'
                )
            )

            pills = []  # pills rendered below validation result
            if vd.all_ok:
                pills = [
                    f"{event['type']}",
                ]
                for name in ('view', 'session', 'application'):
                    if identifier := event.get(name, {}).get('id'):
                        pills.append(f'{name}.id: {identifier}')

            obj['events'].append({
                'pills': pills,
                'pretty_json': json.dumps(event, indent=4),
                'rum_validation': vd
            })

        return CardTab(title=f'Events ({len(self.event_jsons)})', template='rum/events_view.html', object=obj)

    def as_json(self) -> _RumSchemaJson:
        return {
            "headers": self.headers,
            "data": self.data_as_text,
            "decompressed_data": self.decompressed_data
        }

    def events_metadata(self) -> CardTab:
        data = self.events_data()
        data.title = 'Metadata'
        data.template = 'rum/events_metadata.html'
        return data

    @staticmethod
    @override
    def matches(method: str, path: str) -> bool:
        return method == 'POST' and path.startswith('/api/v2/rum')
