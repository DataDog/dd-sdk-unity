# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

"""Create a new evidence bundle from explicit, quiescent build and source paths.

The collector refuses to replace an existing bundle. It preserves file modes and
relative symlinks, and hashes copied bytes without following symlinks. Callers can
append run evidence later and freeze the completed archive separately.
"""

import argparse
import hashlib
import json
import os
import shutil
import stat
from dataclasses import asdict, dataclass
from datetime import UTC, datetime
from pathlib import Path, PurePosixPath
from typing import Literal, cast

from pydantic import TypeAdapter

type ArtifactStatus = Literal[
    'retained', 'not_emitted', 'not_found', 'unavailable', 'not_applicable',
]


@dataclass(frozen=True)
class BundleArtifact:
    role: str
    source: Path | None
    archive_path: str
    status: ArtifactStatus = 'retained'
    note: str | None = None


@dataclass(frozen=True)
class BundleSpec:
    provenance: dict[str, object]
    artifacts: list[BundleArtifact]


def _relative_path(value: str) -> Path:
    if (not value or '\\' in value or '\x00' in value
            or any(part in ('', '.', '..') for part in value.split('/'))
            or ':' in value or PurePosixPath(value).is_absolute()):
        raise ValueError(f'Archive path must be a normalized relative path: {value!r}')
    return Path(value)


def _sha256(path: Path) -> str:
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def _identity(path: Path) -> tuple[int, int, int, int, int]:
    info = path.lstat()
    if not stat.S_ISREG(info.st_mode):
        raise ValueError(f'Source changed type during collection: {path}')
    return info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns, info.st_ctime_ns


def _copy_entry(source: Path, destination: Path, boundary: Path, bundle: Path,
                role: str, inventory: list[dict[str, object]]) -> None:
    info = source.lstat()
    record: dict[str, object] = {
        'role': role,
        'source_path': str(source),
        'archive_path': destination.relative_to(bundle).as_posix(),
        'mode': stat.S_IMODE(info.st_mode),
    }
    if stat.S_ISLNK(info.st_mode):
        target = os.readlink(source)
        # Reject links that would reach outside this artifact after relocation.
        resolved = Path(os.path.abspath(destination.parent / target))
        if (Path(target).is_absolute() or '\\' in target
                or not resolved.is_relative_to(boundary)):
            raise ValueError(f'Symlink escapes its artifact: {source} -> {target}')
        destination.symlink_to(target)
        encoded = os.fsencode(target)
        record.update(kind='symlink', link_target=target, size=len(encoded),
                      sha256=hashlib.sha256(encoded).hexdigest(), hash_basis='symlink_target')
    elif stat.S_ISDIR(info.st_mode):
        destination.mkdir()
        record.update(kind='directory')
        inventory.append(record)
        children = sorted(source.iterdir())
        for child in children:
            _copy_entry(child, destination / child.name, boundary, bundle, role, inventory)
        if children != sorted(source.iterdir()):
            raise ValueError(f'Source directory changed during collection: {source}')
        shutil.copystat(source, destination, follow_symlinks=False)
        return
    elif stat.S_ISREG(info.st_mode):
        identity = _identity(source)
        shutil.copy2(source, destination, follow_symlinks=False)
        digest = _sha256(destination)
        if _sha256(source) != digest or _identity(source) != identity:
            raise ValueError(f'Source file changed during collection: {source}')
        record.update(kind='file', size=destination.stat().st_size, sha256=digest,
                      hash_basis='file_bytes')
    else:
        raise ValueError(f'Unsupported source type: {source}')
    inventory.append(record)


def create_bundle(output: Path, artifacts: list[BundleArtifact],
                  provenance: dict[str, object]) -> Path:
    """Copy artifacts once and return the final manifest path.

    Missing products must have an explicit status; a missing ``retained`` source
    fails collection. Status notes are caller evidence, not inferred build results.
    Relative symlinks may be dangling, but cannot escape the artifact directory.
    Source files must remain unchanged until collection finishes.
    """
    output = Path(os.path.abspath(output))
    # Resolve parents for containment checks, but never follow a destination symlink.
    resolved_output = output.parent.resolve() / output.name
    if output.exists() or output.is_symlink():
        raise FileExistsError(f'Bundle already exists: {output}')
    normalized = TypeAdapter(list[BundleArtifact]).validate_python([
        asdict(artifact) for artifact in artifacts
    ])
    provenance_copy = cast(dict[str, object], json.loads(json.dumps(provenance, allow_nan=False)))
    destinations: list[Path] = []
    for artifact in normalized:
        if not artifact.role.strip():
            raise ValueError('Every artifact needs a role')
        destination = _relative_path(artifact.archive_path)
        if any(destination.is_relative_to(other) or other.is_relative_to(destination)
               for other in destinations):
            raise ValueError(f'Overlapping archive paths: {artifact.archive_path}')
        destinations.append(destination)
        if artifact.status == 'retained':
            if artifact.source is None:
                raise ValueError(f'Retained artifact needs a source: {artifact.role}')
            source = artifact.source
            if not source.exists() and not source.is_symlink():
                raise FileNotFoundError(f'Retained artifact is missing: {source}')
            if (source.is_dir() and not source.is_symlink()
                    and resolved_output.is_relative_to(source.resolve())):
                raise ValueError(f'Bundle output is inside its source: {source}')
    output.parent.mkdir(parents=True, exist_ok=True)
    output.mkdir()  # Exclusive creation also prevents concurrent collectors clobbering it.
    inventory: list[dict[str, object]] = []
    artifact_records: list[dict[str, object]] = []
    try:
        for artifact, relative in zip(normalized, destinations, strict=True):
            source = Path(os.path.abspath(artifact.source)) if artifact.source is not None else None
            destination = output / 'artifacts' / relative
            artifact_records.append({
                'role': artifact.role,
                'status': artifact.status,
                'source_path': str(source) if source is not None else None,
                'archive_path': destination.relative_to(output).as_posix(),
                'note': artifact.note,
            })
            if artifact.status == 'retained':
                assert source is not None
                destination.parent.mkdir(parents=True, exist_ok=True)
                boundary = destination if source.is_dir() and not source.is_symlink() else destination.parent
                _copy_entry(source, destination, boundary, output, artifact.role, inventory)
        manifest = {
            'schema_version': 1,
            'created_at': datetime.now(UTC).isoformat(),
            'provenance': provenance_copy,
            'artifacts': artifact_records,
            'inventory': inventory,
        }
        manifest_path = output / 'manifest.json'
        manifest_path.write_text(json.dumps(manifest, indent=2, allow_nan=False) + '\n')
        return manifest_path
    except BaseException:
        # A copied symbol directory can be read-only; cleanup must not change its source.
        for directory, _, _ in os.walk(output):
            path = Path(directory)
            path.chmod(stat.S_IMODE(path.stat().st_mode) | stat.S_IRWXU)
        shutil.rmtree(output)
        raise


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', required=True, type=Path, help='New bundle directory')
    parser.add_argument('--spec', required=True, type=Path,
                        help='JSON object with provenance and explicit artifact records')
    args = parser.parse_args()
    spec = TypeAdapter(BundleSpec).validate_json(args.spec.read_text())
    print(create_bundle(args.output, spec.artifacts, spec.provenance))
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
