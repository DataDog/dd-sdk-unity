# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

"""
Utility code for finding and invoking the standalone Unity CLI (the `unity` binary).
"""
import json
import shutil
import subprocess
from typing import Literal, TypedDict, overload

from pydantic import TypeAdapter, ValidationError

from dd_sdk_unity.scripts.common import TestMode
from dd_sdk_unity.scripts.common.log import get_default_logger
from dd_sdk_unity.scripts.common.shell import run_cmd_streaming
from dd_sdk_unity.scripts.common.unity.install import (
    UnityInstall,
    UnityVersion,
    resolve_unity_install,
)

# https://docs.unity.com/en-us/unity-cli/unity-cli-reference#exit-codes
_EXIT_CODE_DESCRIPTIONS = {
    1: 'general error',
    2: 'invalid command arguments',
    3: 'authentication or authorization failed',
    4: 'required configuration is missing',
    6: 'operation failed',
    7: 'Unity service or Editor could not be reached',
    8: 'one or more tests failed',
    130: 'cancelled by Ctrl+C (SIGINT)',
    143: 'terminated (SIGTERM)',
}


class _InstalledEditor(TypedDict):
    version: str
    architecture: str
    location: str


class _InstalledModule(TypedDict):
    id: str
    status: str


_INSTALLED_EDITORS = TypeAdapter(list[_InstalledEditor])
_INSTALLED_MODULES = TypeAdapter(list[_InstalledModule])


class UnityCli:
    path: str

    def __init__(self, path: str) -> None:
        self.path = path

    def list_installs(self) -> list[UnityInstall]:
        """Lists installed Unity Editors."""
        log = get_default_logger()
        log.debug('Finding Unity installations...')
        installs = [
            UnityInstall(
                version=UnityVersion.parse(editor['version']),
                architecture=editor['architecture'],
                path=editor['location'],
            )
            for editor in self._list_items('editors', '--installed')
        ]
        for install in installs:
            log.info(f'Found: {install.version} at {install.path}')
        return installs

    def install_version(self, version: UnityVersion | str, modules: list[str]) -> UnityInstall:
        """
        Installs an exact version or numeric version prefix with its modules,
        accepting module license agreements. Unity CLI resolves partial versions.
        """
        log = get_default_logger()
        log.info(f'Installing Unity {version}...')
        exitcode = run_cmd_streaming(
            *self._command('human'), 'install', str(version),
            *self._module_args(modules),
            '--accept-eula',
        )
        self._raise_for_exitcode(exitcode, f'install {version}')
        install = resolve_unity_install(self.list_installs(), str(version))
        if install:
            return install
        raise RuntimeError('Failed to resolve Unity install after successful completion of install command')

    def install_modules(self, version: UnityVersion, modules: list[str]) -> None:
        """Adds modules and their children, accepting module license agreements."""
        if not modules:
            return
        log = get_default_logger()
        log.info(f'Installing modules for Unity {version}...')
        command = [
            *self._command('human'), 'install-modules', '--editor-version', str(version),
            *self._module_args(modules),
            '--accept-eula',
        ]
        # Check for an empty selection before giving the live install the terminal.
        preview = subprocess.run(
            [*command, '--dry-run'], check=False, stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT, text=True,
        )
        output = preview.stdout
        # An empty selection also occurs for invalid IDs, so confirm installation.
        if preview.returncode == 6 and 'Error: No modules found to install.' in output.splitlines():
            inventory = self._list_items('install-modules', '--editor-version', str(version), '--list')
            installed = {module['id'] for module in inventory if module['status'] == 'Installed'}
            if all(module in installed for module in modules):
                log.info(f'Requested modules are already installed for Unity {version}.')
                return
        self._raise_for_exitcode(
            preview.returncode, f'install-modules --editor-version {version} --dry-run', output.strip(),
        )
        exitcode = run_cmd_streaming(*command)
        self._raise_for_exitcode(exitcode, f'install-modules --editor-version {version}')

    def run_build(
        self,
        version: UnityVersion,
        project_path: str,
        target: str,
        execute_method: str,
        output_path: str,
        log_path: str | None = None,
    ) -> int:
        return run_cmd_streaming(
            *self._command('human'), 'build', project_path,
            '--editor-version', str(version),
            '--target', target,
            '--execute-method', execute_method,
            '--output-path', output_path,
            *(['--log-file', log_path] if log_path else []),
            # Build scripts temporarily modify project settings before invoking Unity.
            '--allow-dirty-build',
        )

    def run_tests(
        self,
        version: UnityVersion,
        project_path: str,
        platform: TestMode,
        results_path: str,
        log_path: str,
        *editor_args: str,
        test_filters: list[str] | None = None,
    ) -> int:
        return run_cmd_streaming(
            *self._command('human'), 'test', project_path,
            '--editor-version', str(version),
            '--mode', platform,
            '--report-format', 'junit',
            '--output', results_path,
            *(['--filter', ';'.join(test_filters)] if test_filters else []),
            '--', '-logFile', log_path, *editor_args,
        )

    def _command(self, output_format: str) -> list[str]:
        return [self.path, '--no-banner', '--no-pager', '--non-interactive', '--format', output_format]

    @overload
    def _list_items(self, operation: Literal['editors'], *args: str) -> list[_InstalledEditor]: ...

    @overload
    def _list_items(self, operation: Literal['install-modules'], *args: str) -> list[_InstalledModule]: ...

    def _list_items(self, operation: Literal['editors', 'install-modules'], *args: str) -> list[_InstalledEditor] | list[_InstalledModule]:
        command = ' '.join((operation, *args))
        completed = subprocess.run(
            [*self._command('json'), operation, *args], check=False, capture_output=True, text=True,
        )
        output = completed.stdout
        self._raise_for_exitcode(
            completed.returncode, command, (completed.stderr + output).strip(),
        )
        try:
            result = json.loads(output)
        except json.JSONDecodeError as error:
            raise RuntimeError(f'Invalid JSON from Unity CLI {command}: {output}') from error
        if not isinstance(result, dict) or result.get('success') is not True:
            raise RuntimeError(f'Unity CLI {command} failed: {output}')
        data = result.get('data')
        if not isinstance(data, dict) or not isinstance(data.get('items'), list):
            raise RuntimeError(f'Unexpected list from Unity CLI {command}: {output}')  # noqa: TRY004 -- Invalid CLI output, not a caller argument.
        try:
            if operation == 'editors':
                return _INSTALLED_EDITORS.validate_python(data['items'], strict=True)
            return _INSTALLED_MODULES.validate_python(data['items'], strict=True)
        except ValidationError as error:
            raise RuntimeError(f'Unexpected list from Unity CLI {command}: {output}') from error

    @staticmethod
    def _raise_for_exitcode(exitcode: int, command: str, details: str = '') -> None:
        if exitcode == 0:
            return
        reason = _EXIT_CODE_DESCRIPTIONS.get(exitcode, 'unrecognized exit code')
        message = f'Unity CLI {command} failed (exit {exitcode}: {reason})'
        if details:
            message += f':\n{details}'
        raise RuntimeError(message)

    @staticmethod
    def _module_args(modules: list[str]) -> list[str]:
        return ['--module', *modules, '--child-modules'] if modules else []

    @classmethod
    def require(cls) -> UnityCli:
        """Finds the standalone Unity CLI on PATH, raising if it is missing."""
        path = shutil.which('unity')
        if not path:
            raise RuntimeError('Unity CLI binary not found on PATH')
        get_default_logger().info(f'Found Unity CLI binary at: {path}')
        return cls(path)
