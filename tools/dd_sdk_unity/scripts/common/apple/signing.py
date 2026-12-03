# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2026-Present Datadog, Inc.

"""Install the certificate and provisioning profile used by iOS demo builds."""

import base64
import plistlib
import secrets
import subprocess
from pathlib import Path
from tempfile import TemporaryDirectory
from uuid import UUID


def _security(*args: str, check: bool = True) -> bytes:
    result = subprocess.run(['security', *args], capture_output=True, check=False)
    if check and result.returncode:
        # Commands and their output may contain passwords or profile data.
        raise RuntimeError(f'iOS signing setup failed during {args[0]}')
    return result.stdout


def setup_demo_signing(certificate: str, profile: str, password: str) -> None:
    certificate_data = base64.b64decode(''.join(certificate.split()), validate=True)
    profile_data = base64.b64decode(''.join(profile.split()), validate=True)
    with TemporaryDirectory(prefix='dd-unity-signing-') as directory:
        certificate_path = Path(directory) / 'dev_cert.p12'
        profile_path = Path(directory) / 'demo.mobileprovision'
        certificate_path.write_bytes(certificate_data)
        profile_path.write_bytes(profile_data)

        metadata = plistlib.loads(_security('cms', '-D', '-i', str(profile_path)))
        profile_uuid = str(UUID(metadata['UUID']))
        # Xcode 16 uses the Developer directory; retain the legacy location too.
        for relative in ('Library/MobileDevice/Provisioning Profiles',
                         'Library/Developer/Xcode/UserData/Provisioning Profiles'):
            destination = Path.home() / relative
            destination.mkdir(parents=True, exist_ok=True)
            (destination / f'{profile_uuid}.mobileprovision').write_bytes(profile_data)

        keychain = 'datadog.keychain'
        keychain_password = secrets.token_urlsafe(32)
        _security('delete-keychain', keychain, check=False)
        _security('create-keychain', '-p', keychain_password, keychain)
        _security('set-keychain-settings', '-lut', '21600', keychain)
        _security('unlock-keychain', '-p', keychain_password, keychain)
        _security('import', str(certificate_path), '-P', password,
                  '-A', '-t', 'cert', '-f', 'pkcs12', '-k', keychain)
        _security('list-keychains', '-d', 'user', '-s', keychain, 'login.keychain', 'System.keychain')
        _security('set-key-partition-list', '-S', 'apple-tool:,apple:',
                  '-s', '-k', keychain_password, keychain)
