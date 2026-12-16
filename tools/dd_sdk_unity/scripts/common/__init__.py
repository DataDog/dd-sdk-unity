# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2025-Present Datadog, Inc.

"""
Common library code used by dd-sdk-unity Python scripts.
"""
import argparse
from typing import Literal

type MobilePlatform = Literal['ios', 'android']
type TargetPlatform = MobilePlatform | Literal['webgl', 'macos', 'windows']
type DeviceTarget = Literal['simulator', 'device']
type TestMode = Literal['EditMode', 'PlayMode']


def parse_test_filters(value: str) -> list[str]:
    filters = [part.strip() for part in value.split(',') if part.strip()]
    if not filters:
        raise argparse.ArgumentTypeError('Provide at least one test name or pattern')
    return filters
