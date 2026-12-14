# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

import hashlib
import json
import os
import stat
from pathlib import Path
from typing import cast
from unittest.mock import patch

import pytest

from dd_sdk_unity.scripts.symbolication_bundle import (
    ArtifactStatus,
    BundleArtifact,
    create_bundle,
    main,
)


def test_exact_bytes_modes_and_relative_symlinks_are_retained(tmp_path: Path):
    player = tmp_path / 'player'
    player.mkdir()
    binary = player / 'game.x86_64'
    payload = b'\x00native\xff\x00'
    binary.write_bytes(payload)
    binary.chmod(0o755)
    (player / 'empty').mkdir()
    (player / 'current').symlink_to('game.x86_64')
    (player / 'dangling').symlink_to('optional.debug')
    output = tmp_path / 'bundle'

    manifest_path = create_bundle(output, [BundleArtifact('player', player, 'linux/player')],
                                  {'revision': 'abc123', 'settings': {'development': False}})

    manifest = json.loads(manifest_path.read_text())
    stored = output / 'artifacts/linux/player'
    assert (stored / 'game.x86_64').read_bytes() == payload
    assert stat.S_IMODE((stored / 'game.x86_64').stat().st_mode) == 0o755
    assert (stored / 'empty').is_dir()
    assert os.readlink(stored / 'current') == 'game.x86_64'
    assert os.readlink(stored / 'dangling') == 'optional.debug'
    assert manifest['provenance']['settings'] == {'development': False}
    records = {entry['archive_path']: entry for entry in manifest['inventory']}
    assert records['artifacts/linux/player/game.x86_64'] == {
        'role': 'player', 'source_path': str(binary),
        'archive_path': 'artifacts/linux/player/game.x86_64', 'mode': 0o755,
        'kind': 'file', 'size': len(payload),
        'sha256': hashlib.sha256(payload).hexdigest(), 'hash_basis': 'file_bytes',
    }
    assert records['artifacts/linux/player/current']['hash_basis'] == 'symlink_target'
    binary.write_bytes(b'changed after collection')
    assert (stored / 'game.x86_64').read_bytes() == payload
    # Subsequent run collection remains possible in the same bundle.
    (output / 'run.json').write_text('{}')


def test_absent_artifact_statuses_remain_distinct(tmp_path: Path):
    artifacts = [
        BundleArtifact('mapping', None, 'mapping', 'not_emitted', 'Desktop hook emits no mapping'),
        BundleArtifact('symbols', tmp_path / 'missing.debug', 'symbols', 'not_found'),
        BundleArtifact('engine-symbols', None, 'engine', 'unavailable'),
        BundleArtifact('pdb', None, 'pdb', 'not_applicable'),
    ]
    manifest_path = create_bundle(tmp_path / 'bundle', artifacts, {})
    manifest = json.loads(manifest_path.read_text())
    assert [record['status'] for record in manifest['artifacts']] == [
        'not_emitted', 'not_found', 'unavailable', 'not_applicable',
    ]
    assert manifest['artifacts'][0]['note'] == 'Desktop hook emits no mapping'
    assert manifest['inventory'] == []


def test_missing_retained_product_is_an_error(tmp_path: Path):
    with pytest.raises(FileNotFoundError):
        create_bundle(tmp_path / 'bundle', [BundleArtifact('player', tmp_path / 'absent', 'player')], {})
    assert not (tmp_path / 'bundle').exists()


def test_unknown_status_cannot_silently_skip_an_artifact(tmp_path: Path):
    with pytest.raises(ValueError):
        create_bundle(tmp_path / 'bundle', [
            BundleArtifact('player', None, 'player', cast(ArtifactStatus, 'present')),
        ], {})
    assert not (tmp_path / 'bundle').exists()


@pytest.mark.parametrize('archive_path', ['', '/absolute', '../escape', 'a/../b', './a',
                                         'a//b', 'a/', 'a\\b', 'C:drive', 'nul\x00'])
def test_archive_path_cannot_escape_bundle(tmp_path: Path, archive_path: str):
    with pytest.raises(ValueError, match='normalized relative path'):
        create_bundle(tmp_path / 'bundle', [
            BundleArtifact('optional', None, archive_path, 'not_emitted'),
        ], {})
    assert not (tmp_path / 'bundle').exists()


@pytest.mark.parametrize('second', ['player', 'player/nested', 'player/nested/file'])
def test_overlapping_artifact_paths_are_rejected(tmp_path: Path, second: str):
    with pytest.raises(ValueError, match='Overlapping'):
        create_bundle(tmp_path / 'bundle', [
            BundleArtifact('one', None, 'player', 'not_emitted'),
            BundleArtifact('two', None, second, 'not_emitted'),
        ], {})


@pytest.mark.parametrize('symlink_parent', [False, True])
def test_output_inside_source_is_rejected(tmp_path: Path, symlink_parent: bool):
    source = tmp_path / 'source'
    source.mkdir()
    parent = source
    if symlink_parent:
        parent = tmp_path / 'alias'
        parent.symlink_to(source, target_is_directory=True)
    with pytest.raises(ValueError, match='inside its source'):
        create_bundle(parent / 'bundle', [BundleArtifact('source', source, 'source')], {})
    assert not (source / 'bundle').exists()


def test_existing_bundle_is_never_replaced(tmp_path: Path):
    output = tmp_path / 'bundle'
    output.mkdir()
    existing = output / 'manifest.json'
    existing.write_text('previous evidence')
    with pytest.raises(FileExistsError):
        create_bundle(output, [], {})
    assert existing.read_text() == 'previous evidence'


def test_existing_dangling_destination_symlink_is_never_replaced(tmp_path: Path):
    output = tmp_path / 'bundle'
    output.symlink_to('missing')
    with pytest.raises(FileExistsError):
        create_bundle(output, [], {})
    assert output.is_symlink()


@pytest.mark.parametrize('target', ['../outside', '/absolute/path'])
def test_escaping_symlinks_fail_without_leaving_a_bundle(tmp_path: Path, target: str):
    source = tmp_path / 'player'
    source.mkdir()
    (source / 'escape').symlink_to(target)
    with pytest.raises(ValueError, match='Symlink escapes'):
        create_bundle(tmp_path / 'bundle', [BundleArtifact('player', source, 'player')], {})
    assert not (tmp_path / 'bundle').exists()


def test_special_files_are_rejected_without_blocking(tmp_path: Path):
    source = tmp_path / 'fifo'
    os.mkfifo(source)
    with pytest.raises(ValueError, match='Unsupported source type'):
        create_bundle(tmp_path / 'bundle', [BundleArtifact('source', source, 'fifo')], {})
    assert not (tmp_path / 'bundle').exists()


def test_failed_collection_cleans_readonly_copy_without_changing_source(tmp_path: Path):
    source = tmp_path / 'symbols'
    source.mkdir()
    (source / 'image.debug').write_bytes(b'symbols')
    source.chmod(0o555)
    fifo = tmp_path / 'fifo'
    os.mkfifo(fifo)
    try:
        with pytest.raises(ValueError, match='Unsupported source type'):
            create_bundle(tmp_path / 'bundle', [
                BundleArtifact('symbols', source, 'symbols'),
                BundleArtifact('bad', fifo, 'fifo'),
            ], {})
        assert not (tmp_path / 'bundle').exists()
        assert stat.S_IMODE(source.stat().st_mode) == 0o555
    finally:
        source.chmod(0o755)


def test_changed_source_fails_collection(tmp_path: Path):
    source = tmp_path / 'source.txt'
    source.write_text('original')
    from dd_sdk_unity.scripts import symbolication_bundle
    original_copy = symbolication_bundle.shutil.copy2

    def changing_copy(source_path: Path, destination: Path, *, follow_symlinks: bool):
        result = original_copy(source_path, destination, follow_symlinks=follow_symlinks)
        source_path.write_text('changed while copying')
        return result

    with (patch.object(symbolication_bundle.shutil, 'copy2', changing_copy),
          pytest.raises(ValueError, match='changed during collection')):
        create_bundle(tmp_path / 'bundle', [BundleArtifact('source', source, 'source.txt')], {})
    assert not (tmp_path / 'bundle').exists()


def test_cli_reads_explicit_spec(tmp_path: Path, monkeypatch: pytest.MonkeyPatch):
    source = tmp_path / 'source.txt'
    source.write_text('source snapshot')
    spec = tmp_path / 'spec.json'
    spec.write_text(json.dumps({
        'provenance': {'revision': '123'},
        'artifacts': [{'role': 'source', 'source': str(source), 'archive_path': 'source.txt'}],
    }))
    output = tmp_path / 'bundle'
    monkeypatch.setattr('sys.argv', ['bundle', '--output', str(output), '--spec', str(spec)])
    assert main() == 0
    assert (output / 'artifacts/source.txt').read_text() == 'source snapshot'
