# Unless explicitly stated otherwise, all files in this repository are licensed under the
# Apache License Version 2.0. This product includes software developed at Datadog
# (https://www.datadoghq.com/). Copyright 2025-Present Datadog, Inc.

"""
Generates a packaged build of a demo Unity project for either Android or iOS.
"""
import argparse
import os
import plistlib
import shutil
from pathlib import Path

from dd_sdk_unity.dependencies import native_assets
from dd_sdk_unity.scripts.common import TargetPlatform
from dd_sdk_unity.scripts.common.apple import run_xcodebuild
from dd_sdk_unity.scripts.common.apple.signing import setup_demo_signing
from dd_sdk_unity.scripts.common.ddconfig import DatadogRuntimeConfig, modified_datadog_settings
from dd_sdk_unity.scripts.common.log import init_logger
from dd_sdk_unity.scripts.common.unity import UnityCli, resolve_unity_install

__repo_root__ = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..'))

__default_demo_project_root__ = os.path.join(__repo_root__, 'samples', 'Demo Data')
__default_demo_project_unity_version__ = '2022'


def build_demo(unity_version_prefix: str, project_root: str, platform: TargetPlatform, config: DatadogRuntimeConfig) -> int:
    if platform not in ('ios', 'android'):
        raise ValueError(f'Demo builds are not supported for platform: {platform}')

    certificate = os.environ.pop('CERT_BASE64', None)
    profile = os.environ.pop('PROFILE_BASE64', None)
    password = os.environ.pop('KEY_SECRET', None)

    log = init_logger()

    # Check to see if we have the required Unity version installed
    unity_cli = UnityCli.require()
    unity_installs = unity_cli.list_installs()
    unity_install = resolve_unity_install(unity_installs, unity_version_prefix)
    if not unity_install:
        raise RuntimeError(f'No Unity version matching {unity_version_prefix} is installed')

    # The target Unity project must have a BuildCommands.cs file that follows our
    # internal conventions; sanity-check that it exists
    build_commands_cs_path = os.path.join(project_root, 'Assets', 'Editor', 'BuildCommands.cs')
    if not os.path.isfile(build_commands_cs_path):
        raise RuntimeError(f'Invalid Unity project: no BuildCommands script at {build_commands_cs_path}')

    native_assets.ensure()

    target = {'android': 'Android', 'ios': 'iOS'}[platform]
    output_path = os.path.abspath(os.path.join(project_root, 'Build', target))
    if platform == 'android':
        output_path = os.path.join(output_path, 'datadog-demo.apk')

    # Temporarily modify the project's DatadogSettings asset to adopt our desired config
    with modified_datadog_settings(project_root, config):
        # Run the Unity build: for iOS this generates an Xcode project; for other
        # platforms it generates the final packaged build
        exitcode = unity_cli.run_build(
            unity_install.version, project_root, target, 'BuildCommands.BuildHeadless',
            output_path,
        )
        if exitcode != 0:
            log.error(f'Unity CLI build exited with status code {exitcode}.')
            return exitcode
        log.info('Unity build finished successfully.')

    # On Android, Unity should have written an .apk, in which case we're done
    if platform == 'android':
        if not os.path.isfile(output_path):
            raise RuntimeError(f'APK not found after successful Android build: {output_path}')
        log.info(output_path)
        return 0

    # On iOS, Unity just generates an Xcode project, so we need to invoke an Xcode
    # build to generate our final iOS app
    if platform == 'ios':
        ios_build_dir = output_path
        if not os.path.isdir(ios_build_dir):
            raise RuntimeError(f'Xcode project not found after successful iOS build: {ios_build_dir}')

        # Ensure that we're working from a clean Xcode project; clear any existing artifacts
        ios_derived_data_dir = os.path.join(ios_build_dir, 'build')
        if os.path.isdir(ios_derived_data_dir):
            log.info(f'Removing existing derived data directory: {ios_derived_data_dir}')
            shutil.rmtree(ios_derived_data_dir)

        ios_export_dir = os.path.join(ios_build_dir, 'export')
        if os.path.isdir(ios_export_dir):
            log.info(f'Removing existing export directory: {ios_export_dir}')
            shutil.rmtree(ios_export_dir)

        # CI exports empty values when unavailable; local builds use installed credentials.
        if certificate and profile and password:
            setup_demo_signing(certificate, profile, password)
        elif None not in (certificate, profile, password):
            log.info('Signing configuration unavailable; building an unsigned device app.')
            run_xcodebuild(ios_build_dir, [
                '-derivedDataPath', './build',
                '-project', 'Unity-iPhone.xcodeproj',
                '-scheme', 'Unity-iPhone',
                '-configuration', 'Release',
                '-sdk', 'iphoneos',
                '-destination', 'generic/platform=iOS',
                'CODE_SIGNING_ALLOWED=NO',
                'build',
            ])
            apps = list((Path(ios_derived_data_dir) / 'Build/Products/Release-iphoneos').glob('*.app'))
            if len(apps) != 1:
                raise RuntimeError(f'Expected one unsigned device app, found {len(apps)}')
            app_path = Path(ios_export_dir) / apps[0].name
            shutil.copytree(apps[0], app_path, symlinks=True)
            log.info(f'Unsigned device app (requires signing before installation): {app_path}')
            return 0

        export_options_path = os.path.join(project_root, 'exportOptions.plist')
        with open(export_options_path, 'rb') as fp:
            export_options = plistlib.load(fp)
        bundle_identifier = export_options['distributionBundleIdentifier']
        provisioning_profile = export_options['provisioningProfiles'][bundle_identifier]
        development_team = export_options['teamID']

        # Run Xcode's 'archive' command to build the project for iOS, placing the build
        # artifacts (i.e. UnityDemoApp.app) in a 'build' subdirectory, then packaging that build
        # into an .xcarchive file. No -workspace: EDM4U's CocoaPods resolution is no
        # longer part of the iOS dependency pipeline, so Unity never generates a
        # Unity-iPhone.xcworkspace here -- only the plain .xcodeproj.
        run_xcodebuild(ios_build_dir, [
            '-derivedDataPath', './build',
            '-project', 'Unity-iPhone.xcodeproj',
            '-scheme', 'Unity-iPhone',
            '-destination', 'generic/platform=iOS',
            '-archivePath', './Unity-iPhone.xcarchive',
            'CODE_SIGN_STYLE=Manual',
            f'DEVELOPMENT_TEAM={development_team}',
            f'PROVISIONING_PROFILE_SPECIFIER={provisioning_profile}',
            'archive',
        ])

        # Bundle a final .ipa file from that .xcarchive, placing it in 'export'
        run_xcodebuild(ios_build_dir, [
            '-exportArchive',
            '-archivePath', './Unity-iPhone.xcarchive',
            '-exportPath', './export',
            '-exportOptionsPlist', '../../exportOptions.plist',
        ])

        # Verify that we have an .ipa archive in the expected location
        ipa_path = os.path.join(ios_export_dir, 'UnityDemoApp.ipa')
        if not os.path.isfile(ipa_path):
            raise RuntimeError(f'IPA not found after successful iOS build: {ipa_path}')
        log.info(ipa_path)
        return 0


def main() -> int:
    parser = argparse.ArgumentParser(description='Build the Demo Data project, configured appropriately')
    parser.add_argument('--unity-version', '-u', default=__default_demo_project_unity_version__, help='The target version of Unity to build with; may be a partial specifier (e.g. "6000", "2023.3")')
    parser.add_argument('--project', '-p', default=__default_demo_project_root__, help="Path to the root directory of the Unity project to load; defaults to 'samples/Demo Data' in this repo")
    parser.add_argument('--platform', choices=['ios', 'android'], required=True, help='The platform to build an app bundle for')
    parser.add_argument('--custom-endpoint', type=str, help='The URL for a custom intake endpoint to be used during tests')
    parser.add_argument('--client-token', required=True, help='The Datadog client token to use in the packaged application')
    parser.add_argument('--application-id', required=True, help='The RUM Application ID for the packaged application')
    args = parser.parse_args()

    config = DatadogRuntimeConfig(
        custom_endpoint=args.custom_endpoint,
        client_token=args.client_token,
        rum_application_id=args.application_id,
    )

    return build_demo(args.unity_version, args.project, args.platform, config)
