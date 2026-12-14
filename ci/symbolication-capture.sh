#!/usr/bin/env bash
# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.
set -euo pipefail
cd "${CI_PROJECT_DIR:-$(pwd)}"
if [[ -f .venv/bin/activate ]]; then source .venv/bin/activate; fi
export PYTHONPATH="$PWD/tools${PYTHONPATH:+:$PYTHONPATH}"

if [[ "$1" == runtime-dependencies ]]; then
    mkdir -p .build/symbolication-ci/diagnostics
    privilege=(env)
    can_install=false
    if [[ $(id -u) == 0 ]]; then
        can_install=true
    elif command -v sudo >/dev/null && sudo -n true 2>/dev/null; then
        privilege=(sudo -n)
        can_install=true
    fi
    {
        printf 'CI_JOB_IMAGE=%s\n' "${CI_JOB_IMAGE:-unknown}"
        id
        if [[ -f /etc/os-release ]]; then cat /etc/os-release; fi
        if "$can_install"; then
            "${privilege[@]}" apt-get update
            libraries=()
            for library in libglib2.0-0 libcurl4 libasound2 libssl3; do
                if apt-cache show "${library}t64" >/dev/null 2>&1; then
                    libraries+=("${library}t64")
                else
                    libraries+=("$library")
                fi
            done
            "${privilege[@]}" env DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
                ca-certificates libstdc++6 libgcc-s1 zlib1g libicu-dev libgssapi-krb5-2 libunwind8 \
                "${libraries[@]}" libx11-6 libxcursor1 libxrandr2 libxi6 libxinerama1 libgl1 \
                libegl1 libvulkan1 xvfb xauth binutils file
        else
            echo 'No root or usable passwordless sudo; using existing image dependencies.'
            echo 'Actual player launch, complete diagnostics and accepted RUM views determine success.'
            runtime_deps="$PWD/.build/symbolication-ci/runtime-deps"
            mkdir -p "$runtime_deps/apt/lists/partial" "$runtime_deps/apt/cache/archives/partial" \
                "$runtime_deps/debs"
            apt_options=(-o "Dir::State::Lists=$runtime_deps/apt/lists" \
                -o "Dir::Cache=$runtime_deps/apt/cache" -o Debug::NoLocking=1)
            apt-get "${apt_options[@]}" update
            icu_package=$(apt-cache "${apt_options[@]}" pkgnames libicu \
                | awk '/^libicu[0-9]+$/' | sort -V | tail -n 1)
            if [[ -z "$icu_package" ]]; then
                echo 'No distro ICU runtime package found in the task-owned APT lists.' >&2
                exit 1
            fi
            apt-cache "${apt_options[@]}" policy "$icu_package" > "$runtime_deps/package-policy.txt"
            icu_version=$(awk '/Candidate:/ {print $2}' "$runtime_deps/package-policy.txt")
            if [[ -z "$icu_version" || "$icu_version" == '(none)' ]]; then
                echo "No candidate version for $icu_package." >&2
                exit 1
            fi
            apt-cache "${apt_options[@]}" show "$icu_package=$icu_version" > "$runtime_deps/package.txt"
            (
                cd "$runtime_deps/debs"
                apt-get "${apt_options[@]}" --print-uris download "$icu_package=$icu_version" \
                    > "$runtime_deps/source-uris.txt"
                apt-get "${apt_options[@]}" download "$icu_package=$icu_version"
            )
            for package in "$runtime_deps"/debs/*.deb; do
                dpkg-deb -x "$package" "$runtime_deps"
            done
            python3 - "$runtime_deps" "$icu_package" "$icu_version" <<'ICU_METADATA'
import hashlib
import json
import re
import sys
from pathlib import Path

root = Path(sys.argv[1])
expected = re.search(r'^SHA256: ([0-9a-fA-F]{64})$', (root / 'package.txt').read_text(), re.M)
packages = list((root / 'debs').glob('*.deb'))
if len(packages) != 1 or expected is None:
    raise RuntimeError('Expected one ICU package with repository SHA256 metadata')
digest = hashlib.sha256(packages[0].read_bytes()).hexdigest()
if digest.lower() != expected[1].lower():
    raise RuntimeError('Downloaded ICU package SHA256 differs from repository metadata')
libraries = [path for path in (root / 'usr/lib/x86_64-linux-gnu').glob('libicu*.so.*')
             if path.is_file() and not path.is_symlink()]
if not libraries:
    raise RuntimeError('ICU package contains no x64 runtime libraries')
metadata = dict(package=sys.argv[2], version=sys.argv[3], deb=packages[0].name, sha256=digest,
                repository_sha256_matches=True, source_uris=(root / 'source-uris.txt').read_text(),
                libraries=[dict(path=str(path.relative_to(root)), size=path.stat().st_size,
                                sha256=hashlib.sha256(path.read_bytes()).hexdigest()) for path in libraries])
(root / 'package-provenance.json').write_text(json.dumps(metadata, indent=2) + '\n')
ICU_METADATA
            if command -v ldd >/dev/null; then
                for library in "$runtime_deps"/usr/lib/x86_64-linux-gnu/libicu*.so.*; do
                    printf '\nldd %s\n' "$library"
                    LD_LIBRARY_PATH="$runtime_deps/usr/lib/x86_64-linux-gnu${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" \
                        ldd "$library" || true
                done
            fi
        fi
        cache=.build/symbolication-ci/diagnostics/ldconfig.txt
        if command -v ldconfig >/dev/null; then
            ldconfig -p > "$cache" 2>&1 || true
        elif [[ -x /sbin/ldconfig ]]; then
            /sbin/ldconfig -p > "$cache" 2>&1 || true
        else
            echo 'ldconfig is unavailable; dependency availability remains unverified.' > "$cache"
        fi
        cat "$cache"
        for family in libcurl libicu libssl libcrypto; do
            if ! awk -v family="$family" '$1 ~ "^" family {found=1} END {exit !found}' "$cache"; then
                printf '%s is not listed in the loader cache; availability is unverified.\n' "$family"
            fi
        done
        if command -v ldd >/dev/null; then
            while IFS= read -r library; do
                printf '\nldd %s\n' "$library"
                ldd "$library" || true
            done < <(awk '/lib(curl|icu|ssl|crypto).*=>/ {print $NF}' "$cache" | sort -u)
        else
            echo 'ldd is unavailable; actual player launch remains required.'
        fi
    } 2>&1 | tee .build/symbolication-ci/diagnostics/runtime-dependencies.log
    exit
fi

python3 - "$1" <<'PY'
import hashlib
import json
import os
import platform
import shutil
import signal
import subprocess
import sys
import traceback
from contextlib import contextmanager
from pathlib import Path
from urllib.request import Request, urlopen

repo = Path.cwd()
root = repo / '.build/symbolication-ci'
diagnostics = root / 'diagnostics'
diagnostics.mkdir(parents=True, exist_ok=True)


def expected_behavior():
    mode = os.environ.get('DD_UNITY_CAPTURE_EXPECTATION', 'desktop_errors_unimplemented')
    if mode != 'desktop_errors_unimplemented':
        raise ValueError(f'Unsupported capture expectation: {mode}')
    sources = {
        'packages/Datadog.Unity/Runtime/Desktop/DatadogDesktopRum.cs': 'AddError has an empty body',
        'packages/Datadog.Unity/Runtime/Desktop/DatadogDesktopPlatform.cs': 'Core and RUM initialize without crash-reporting registration',
        'packages/Datadog.Unity/Editor/Desktop/DesktopDependencyVersion.json': 'Pinned native SDK artifacts and checksums',
    }
    return {
        'mode': mode,
        'inspected_sdk_baseline': 'a5fbb388',
        'required_platform_adapter': 'Datadog.Unity.Desktop.DatadogDesktopPlatform',
        'required_transport': 'An accepted RUM view with each probe capture ID as view.name',
        'expected_rum_error_events': 0,
        'expected_rum_crash_events': 0,
        'source_evidence': [dict(path=path, finding=finding,
                                 sha256=hashlib.sha256((repo / path).read_bytes()).hexdigest()
                                 if (repo / path).is_file() else None)
                            for path, finding in sources.items()],
    }


def write(path, value):
    path.write_text(json.dumps(value, indent=2) + '\n')


def build_candidate_artifacts():
    from dd_sdk_unity.scripts.symbolication_bundle import BundleArtifact
    artifacts = []
    discoveries = []

    def add(role, source, archive_path):
        status = 'unavailable' if source is None else ('retained' if source.exists() else 'not_found')
        note = 'Candidate only; matching player/native/PDB identities have not been verified.'
        artifacts.append(BundleArtifact(role, source, archive_path, status, note))
        discoveries.append(dict(role=role, source_path=str(source) if source is not None else None,
                                archive_path='artifacts/' + archive_path,
                                source_status='available' if status == 'retained' else status,
                                identity_match_status='unverified'))

    bee = repo / 'samples/Datadog Sample/Library/Bee/artifacts'
    managed = {bee / 'LinuxStandalonePlayerBuildProgram/ManagedAssemblies'}
    for program in bee.glob('*Linux*PlayerBuildProgram*'):
        managed.update(program.rglob('ManagedAssemblies'))
    selected = []
    for path in sorted(managed):
        if not any(path.is_relative_to(parent) for parent in selected):
            selected.append(path)
            add('candidate-linux-bee-managed', path, 'candidates/bee/' + path.relative_to(bee).as_posix())
    names = {path.with_suffix('.pdb').name for path in (root / 'products/player').rglob('*.dll')}
    for path in sorted(bee.rglob('*.pdb')):
        if path.name in names and not any(path.is_relative_to(parent) for parent in selected):
            add('candidate-shipped-assembly-named-pdb', path,
                'candidates/bee-named-pdb/' + path.relative_to(bee).as_posix())
            assembly = path.with_suffix('.dll')
            if assembly.is_file():
                add('candidate-pdb-companion-assembly', assembly,
                    'candidates/bee-named-pdb/' + assembly.relative_to(bee).as_posix())

    evidence_path = root / 'products/player/build-evidence.json'
    evidence = json.loads(evidence_path.read_text()) if evidence_path.is_file() else {}
    editor = Path(evidence['editorPath']) if evidence.get('editorPath') else None
    app = next((path for path in (editor, *editor.parents) if path.suffix == '.app'), None) if editor else None
    module_roots = ([app.parent / 'PlaybackEngines/LinuxStandaloneSupport',
                     app / 'Contents/PlaybackEngines/LinuxStandaloneSupport'] if app else [])
    diagnostic_dac = []
    for index, module in enumerate(module_roots):
        for role, relative in (
                ('release-coreclr', 'Variations/linux64_player_nondevelopment_coreclr'),
                ('unity-managed', 'Variations/coreclr/Managed'),
                ('shared-runtime', 'Variations/CoreCLRShared/x64/CoreCLR')):
            add('candidate-linux-module-' + role, module / relative,
                f'candidates/linux-module-{index}/{role}')
        runtime = module / 'Variations/CoreCLRShared/x64/CoreCLR'
        dacs = sorted(module.rglob('libmscordaccore.so'))
        diagnostic_dac.append(dict(module_root=str(module),
                                   source_status='available' if dacs else 'not_found',
                                   candidate_paths=[str(path) for path in dacs],
                                   identity_match_status='unverified'))
        for dac in dacs:
            if not dac.is_relative_to(runtime):
                for path in (dac, Path(str(dac) + '.dbg'), Path(str(dac) + '.debug')):
                    add('candidate-linux-diagnostic-dac', path,
                        f'candidates/linux-module-{index}/additional-dac/' + path.relative_to(module).as_posix())
    if not module_roots:
        add('candidate-linux-installed-module', None, 'candidates/linux-module-unlocated')
    write(diagnostics / 'candidate-discovery.json', dict(
        evidence_kind='candidate_selection_not_symbol_identity_proof', editor_path=str(editor) if editor else None,
        candidates=discoveries, diagnostic_dac=diagnostic_dac))
    return artifacts


def diagnostic_available(command, stream):
    if shutil.which(command[0]) is not None:
        return True
    stream.write((json.dumps({'diagnostic_status': 'unavailable', 'command': command}) + '\n').encode())
    return False


def logged(command, name, timeout=120, *, optional=False):
    with (diagnostics / name).open('wb') as stream:
        if optional and not diagnostic_available(command, stream):
            return None
        process = subprocess.Popen(command, stdout=stream, stderr=subprocess.STDOUT, start_new_session=True)
        try:
            return process.wait(timeout=timeout)
        except BaseException:
            stop(process)
            raise


def build():
    write(diagnostics / 'expected-behavior.json', expected_behavior())
    native_library = repo / 'packages/Datadog.Unity/Plugins/Desktop/SDK/Linux/libddsdkcpp.so'
    if not native_library.is_file() or not native_library.with_suffix('.so.debug').is_file():
        raise RuntimeError('Stage the pinned Linux C++ SDK and debug symbols before building')
    editor = os.environ.get('DD_UNITY_CAPTURE_EDITOR', '6000.7.0f1')
    output = root / 'products/player/Probe'
    output.parent.mkdir(parents=True)
    spec = diagnostics / 'build-spec.json'
    write(spec, dict(captureId=f'linux-coreclr-{os.environ["CI_JOB_ID"]}', backend='CoreCLR',
                     target='StandaloneLinux64', architecture='x86_64', outputPath=str(output),
                     outputSymbols=True, managedSymbols=True))
    os.environ['DD_UNITY_CAPTURE_BUILD_SPEC'] = str(spec)
    os.environ['DD_UNITY_CAPTURE_REVISION'] = os.environ['CI_COMMIT_SHA']
    subprocess.run(['git', 'archive', '--format=tar', f'--output={diagnostics / "source.tar"}',
                    'HEAD'], check=True)
    logged(['git', 'diff', '--binary', 'HEAD'], 'source.patch')
    logged(['unity', 'editors', '--installed', '--format', 'json'], 'editors.json')
    code = logged(['unity', 'build', str(repo / 'samples/Datadog Sample'),
                   '--editor-version', editor, '--target', 'StandaloneLinux64',
                   '--execute-method', 'Datadog.Unity.SymbolicationCapture.Editor.SymbolicationCaptureBuild.Build',
                   '--output', str(output), '--log-file', str(diagnostics / 'build.log'),
                   '--allow-dirty-build', '--timeout', '1200', '--format', 'json'],
                  'build-command.log', 1250)
    write(diagnostics / 'build-process.json', {'exit_code': code})
    logged(['git', 'diff', '--binary', 'HEAD'], 'source-after-build.patch')
    for name in ('manifest.json', 'packages-lock.json'):
        source = repo / 'samples/Datadog Sample/Packages' / name
        if source.is_file():
            shutil.copy2(source, diagnostics / name)
    evidence = json.loads((output.parent / 'build-evidence.json').read_text())
    if (code or evidence['status'] != 'built' or evidence['result'] != 'Succeeded'
            or evidence['development'] or not evidence['settingsRestored'] or not output.is_file()):
        raise RuntimeError('No verified release Linux build; inspect build diagnostics')


def stop(process):
    if process.poll() is None:
        os.killpg(process.pid, signal.SIGTERM)
        try:
            process.wait(timeout=5)
        except subprocess.TimeoutExpired:
            os.killpg(process.pid, signal.SIGKILL)
            process.wait(timeout=5)


@contextmanager
def mock_server():
    from dd_sdk_unity.scripts.integration_test_setup import IntegrationTestEnvironment
    environment = IntegrationTestEnvironment(repo / 'samples/Datadog Sample')
    process = environment.start(port=5100)
    try:
        yield
    finally:
        environment.stop(process)


def require_desktop_sdk(record, mode):
    if (record['platformAdapter'] != expected_behavior()['required_platform_adapter']
            or record['noOpPlatformObserved'] or record['noOpRumObserved']):
        raise RuntimeError(f'{mode} did not initialize the real desktop SDK; no-op is not valid gap evidence')


def validate_transport(summary, events, accepted_events):
    summary['rum_error_event_count'] = sum(event.get('type') == 'error' for event in events)
    summary['rum_crash_event_count'] = sum((event.get('error') or {}).get('is_crash') is True for event in events)
    summary['rum_event_count'] = len(events)
    summary['accepted_rum_event_count'] = len(accepted_events)
    summary['payload_expectation'] = 'marked_native_rum_views_required_with_zero_rum_error_and_crash_events'
    summary['status'] = 'validating_transport'
    write(diagnostics / 'run-summary.json', summary)
    for probe in summary['probes']:
        probe['accepted_view_event_count'] = sum(event.get('type') == 'view'
                                                 and (event.get('view') or {}).get('name') == probe['capture_id']
                                                 for event in accepted_events)
        if not probe['accepted_view_event_count']:
            raise RuntimeError(f'Missing accepted native RUM view payload: {probe["capture_id"]}')
    if summary['rum_error_event_count'] or summary['rum_crash_event_count']:
        raise RuntimeError('Observed RUM errors/crashes contradict desktop_errors_unimplemented expectation')
    summary['status'] = 'captured_desktop_views_errors_and_crashes_unimplemented'
    write(diagnostics / 'run-summary.json', summary)


def run():
    if platform.machine().lower() not in ('x86_64', 'amd64'):
        raise RuntimeError('Capture requires the native x64 runner route')
    incoming = root / 'input'
    incoming.mkdir()
    subprocess.run(['tar', '-xzf', str(repo / '.build/symbolication-build.tar.gz'),
                    '-C', str(incoming)], check=True)
    player = incoming / 'bundle/artifacts/products/player/Probe'
    logged(['uname', '-a'], 'uname.log')
    shutil.copy2('/etc/os-release', diagnostics / 'os-release')
    logged(['file', str(player)], 'player-file.log', optional=True)
    with player.open('rb') as executable:
        header = executable.read(20)
    if (header[:6] != b'\x7fELF\x02\x01' or int.from_bytes(header[18:20], 'little') != 62
            or not os.access(player, os.X_OK)):
        raise RuntimeError('Player must be an executable Linux x64 ELF image')
    logged(['ldd', str(player)], 'player-ldd.log', optional=True)
    logged(['readelf', '-n', str(player)], 'player-notes.log', optional=True)
    with (diagnostics / 'native-images.log').open('wb') as stream:
        images = []
        for path in sorted(incoming.rglob('*')):
            if path.is_file():
                with path.open('rb') as image:
                    if image.read(4) == b'\x7fELF':
                        images.append(path)
        for image in images:
            for command in (['file', str(image)], ['readelf', '-n', str(image)], ['ldd', str(image)]):
                if diagnostic_available(command, stream):
                    subprocess.run(command, stdout=stream, stderr=subprocess.STDOUT, timeout=10, check=False)
    storage = root / 'storage'
    storage.mkdir()
    os.environ.update(XDG_CONFIG_HOME=str(storage / 'config'), XDG_CACHE_HOME=str(storage / 'cache'),
                      DD_UNITY_CAPTURE_DIRECTORY=str(root / 'requests'))
    endpoint = 'http://127.0.0.1:5100'
    summary = {'evidence_kind': 'capture_supervisor_not_sdk_payload',
               'expected_behavior': expected_behavior(), 'status': 'collecting', 'probes': []}
    write(diagnostics / 'run-summary.json', summary)
    with mock_server():
        try:
            control = Request(endpoint + '/capture-control', data=b'{"kind":"capture_control_not_sdk_payload"}',
                              headers={'Content-Type': 'application/json'})
            with urlopen(control, timeout=5) as response:
                if response.status != 202:
                    raise RuntimeError('Capture-control request was not accepted')
            crashed_id = None
            crashed_storage = None
            for mode in ('managed', 'native-crash', 'relaunch'):
                capture_id = f'linux-coreclr-{os.environ["CI_JOB_ID"]}-{mode}'
                directory = root / 'probes' / mode
                directory.mkdir(parents=True)
                env = dict(os.environ, DD_UNITY_CAPTURE_ID=capture_id, DD_UNITY_CAPTURE_MODE=mode,
                           DD_UNITY_CAPTURE_DIR=str(directory), DD_UNITY_CAPTURE_ENDPOINT=endpoint,
                           DD_UNITY_CAPTURE_WAIT_SECONDS='15', DD_UNITY_CAPTURE_PREVIOUS_ID=crashed_id or '')
                runtime_libraries = root / 'runtime-deps/usr/lib/x86_64-linux-gnu'
                if runtime_libraries.is_dir():
                    env['LD_LIBRARY_PATH'] = str(runtime_libraries) + (
                        os.pathsep + env['LD_LIBRARY_PATH'] if env.get('LD_LIBRARY_PATH') else '')
                with (directory / 'console.log').open('wb') as console:
                    process = subprocess.Popen([str(player), '-batchmode', '-nographics', '-logFile',
                                                str(directory / 'player.log')], env=env,
                                               stdout=console, stderr=subprocess.STDOUT, start_new_session=True)
                    try:
                        code = process.wait(timeout=120)
                    except subprocess.TimeoutExpired:
                        stop(process)
                        write(directory / 'process.json', {'timed_out': True, 'exit_code': process.returncode})
                        raise RuntimeError(f'{mode} timed out; this is not crash evidence') from None
                write(directory / 'process.json', {'timed_out': False, 'exit_code': code,
                                                   'signal': -code if code < 0 else None})
                record = json.loads((directory / 'runtime-diagnostics.json').read_text())
                required = {'AE', 'AS', 'AU', 'nested', 'async'}
                if (record['captureId'] != capture_id or record['backend'] != 'CoreCLR'
                        or not record['coreLibrary'].startswith('System.Private.CoreLib,')
                        or record['development'] or record['platform'] != 'LinuxPlayer'
                        or not required.issubset({entry['scenario'] for entry in record['exceptions']})):
                    raise RuntimeError(f'{mode} did not produce complete release-player diagnostics')
                require_desktop_sdk(record, mode)
                if mode == 'native-crash':
                    if code >= 0 or record['status'] != 'native_crash_requested_process_termination_unverified':
                        raise RuntimeError('Native crash was not confirmed by signal termination')
                    crashed_id, crashed_storage = capture_id, record['persistentDataPath']
                    if Path(crashed_storage).is_dir():
                        shutil.copytree(crashed_storage, root / 'probes/storage-before-relaunch', symlinks=True)
                elif code or record['status'] != 'diagnostics_complete_transport_unverified':
                    raise RuntimeError(f'{mode} did not finish normally')
                if mode == 'relaunch' and (record['persistentDataPath'] != crashed_storage
                                          or record['previousCaptureId'] != crashed_id):
                    raise RuntimeError('Crash and relaunch did not preserve storage/identity')
                summary['probes'].append({'mode': mode, 'capture_id': capture_id,
                                          'platform_adapter': record['platformAdapter'],
                                          'no_op_sdk': False})
                write(diagnostics / 'run-summary.json', summary)
        finally:
            with urlopen(endpoint + '/inspect_requests/', timeout=5) as response:
                (diagnostics / 'inspect-requests.json').write_bytes(response.read())
    requests = root / 'requests'
    controls = [path.parent for path in requests.glob('*/request.json')
                if json.loads(path.read_text())['path'] == '/capture-control']
    if (len(controls) != 1 or (controls[0] / 'body.bin').read_bytes()
            != b'{"kind":"capture_control_not_sdk_payload"}'
            or json.loads((controls[0] / 'response.json').read_text())['status_code'] != 202):
        raise RuntimeError('Binary request journal did not capture the control request')
    events = []
    accepted_events = []
    for path in requests.glob('*/events.json'):
        batch = json.loads(path.read_text())
        events.extend(batch)
        status = json.loads((path.parent / 'response.json').read_text())['status_code']
        if 200 <= status < 300:
            accepted_events.extend(batch)
    validate_transport(summary, events, accepted_events)


def archive(kind):
    from dd_sdk_unity.scripts.symbolication_bundle import BundleArtifact, create_bundle
    logged(['git', 'diff', '--binary', 'HEAD'], 'source-at-archive.patch')
    for name in ('manifest.json', 'packages-lock.json'):
        source = repo / 'samples/Datadog Sample/Packages' / name
        if source.is_file():
            shutil.copy2(source, diagnostics / f'package-at-archive-{name}')
    names = ('products', 'diagnostics') if kind == 'build' else (
        'input', 'diagnostics', 'probes', 'requests', 'storage', 'runtime-deps')
    artifacts = [BundleArtifact(name, root / name, name,
                               'retained' if (root / name).exists() else 'not_found') for name in names]
    if kind == 'build':
        artifacts.extend(build_candidate_artifacts())
    server_directory = repo / 'samples/Datadog Sample/Library/DatadogIntegrationTests'
    artifacts.append(BundleArtifact('mock-server-lifecycle', server_directory, 'mock-server-lifecycle',
                                    'retained' if server_directory.exists() else 'not_found'))
    for name, relative in (
            ('native-linux-sdk', 'packages/Datadog.Unity/Plugins/Desktop/SDK/Linux'),
            ('native-sdk-pin', 'packages/Datadog.Unity/Editor/Desktop/DesktopDependencyVersion.json')):
        source = repo / relative if kind == 'build' else root / 'input/bundle/artifacts' / name
        artifacts.append(BundleArtifact(name, source, name, 'retained' if source.exists() else 'not_found'))
    provenance = {key: os.environ.get(key) for key in ('CI_COMMIT_SHA', 'CI_PIPELINE_URL', 'CI_JOB_URL', 'CI_JOB_ID')}
    provenance.update(host_os=platform.platform(), host_architecture=platform.machine(), stage=kind,
                      expected_behavior=expected_behavior())
    create_bundle(root / 'bundle', artifacts, provenance)


mode = sys.argv[1]
if mode in ('build', 'run'):
    try:
        build() if mode == 'build' else run()
    except BaseException:
        write(diagnostics / 'operation-failure.json', {'operation': mode, 'failure': traceback.format_exc()})
        raise
elif mode in ('archive-build', 'archive-run'):
    kind = mode.removeprefix('archive-')
    try:
        archive(kind)
    finally:
        # Preserve raw failure evidence even if inventory creation itself failed.
        source = 'bundle' if (root / 'bundle/manifest.json').is_file() else '.'
        name = 'symbolication-build.tar.gz' if kind == 'build' else 'symbolication-linux.tar.gz'
        subprocess.run(['tar', '-czf', str(repo / '.build' / name), '-C', str(root), source], check=True)
else:
    raise SystemExit(f'Unknown capture operation: {mode}')
PY
