# Contributing

First of all, thanks for contributing!

This document provides some basic guidelines for contributing to this repository. To propose improvements, feel free to submit a PR or [open an issue][issues].

[issues]: https://github.com/DataDog/dd-sdk-unity/issues

## Found a bug?

For any urgent matters (such as outages) or issues concerning the Datadog service or UI, contact our support team through https://docs.datadoghq.com/help/ for direct assistance.

To submit a bug report concerning the Datadog Unity SDK, [open a GitHub Issue][issues]. Use the appropriate template and provide all listed details to help us resolve the issue.

## Prerequisites

To work on the Datadog Unity SDK, you'll need to:

- Install [Unity CLI][unity-cli].
    - To verify: `unity --version`
- Install the [.NET SDK][dotnet-sdk].
- Ensure that you have [Python 3.14][python] installed on your system.
    - To verify: `python3 --version`

[unity-cli]: https://docs.unity.com/en-us/unity-cli/use-unity-cli
[dotnet-sdk]: https://dotnet.microsoft.com/en-us/download
[python]: https://www.python.org/downloads/

### Python tooling

Python dependencies and commands are defined in the root `pyproject.toml`.
The development scripts and mock server share one environment.

Both setups use editable installation, so Python code changes take effect without
reinstalling.

Select `.venv` as your IDE's Python environment to make the development tools
available there.

#### Using pip

Install the tooling from the repository root with pip:

```bash
python3 -m venv .venv
source .venv/bin/activate
python -m pip install --editable .
```

After changing dependencies or command definitions in `pyproject.toml`, repeat
the pip install command.

#### Using uv

Install the tooling from the repository root with [uv][uv]:

```bash
uv sync
source .venv/bin/activate
```

After changing dependencies or command definitions in `pyproject.toml`, run
`uv sync` again. The `dd-unity-*` commands use the existing environment without
syncing it.

[uv]: https://docs.astral.sh/uv/

### Android prerequisites

To build the SDK for Android:

- Ensure that all relevant Unity Editor installs include **Android Build Support**, **OpenJDK**, and **Android SDK & NDK Tools**. The [`install_unity`][install-unity] script installs these modules.
- For Android emulator support in scripts, install the [Android SDK][android-sdk] and the [`cmdline-tools`][cmdline-tools] package.
    - To verify the SDK has successfully installed, check that `$ANDROID_HOME` is set, and `$ANDROID_HOME/cmdline-tools/latest` exists.

[android-sdk]: https://developer.android.com/studio
[cmdline-tools]: https://developer.android.com/tools

### iOS prerequisites

To build the SDK for iOS:

- Ensure that all relevant Unity Editor installs include **iOS Build Support**. The [`install_unity`][install-unity] script installs this module.
- Install [`Xcode`][xcode].
    - To verify Xcode successfully installed, run: `xcodebuild -version`
- Ensure that you've configured Xcode for automatic signing by authenticating with your Apple ID.
- Install [`xcbeautify`][xcbeautify] via `brew install xcbeautify`
    - To verify xcbeautify successfully installed, run: `xcbeautify --version`

[xcode]: https://developer.apple.com/xcode/
[xcbeautify]: https://github.com/cpisciotta/xcbeautify
[ios-dependency-version-json]: ./packages/Datadog.Unity/Editor/iOS/IosDependencyVersion.json
[android-dependency-version-json]: ./packages/Datadog.Unity/Editor/Android/AndroidDependencyVersion.json
[desktop-dependency-version-json]: ./packages/Datadog.Unity/Editor/Desktop/DesktopDependencyVersion.json

## Repository setup

After installing the [Python tooling](#python-tooling), stage the pinned native SDK
assets from the repository root:

```bash
dd-unity-manage-sdk-dependencies stage
```

## Native dependencies

The pin files declare the SDK versions, release ZIPs, SHA-256 checksums, and selected
files. Staged SDK directories are `.gitignore`d in this development repository.
The following paths are relative to `packages/Datadog.Unity/`:

| SDK | Pin file | Staged directory |
| --- | --- | --- |
| iOS | [IosDependencyVersion.json][ios-dependency-version-json] | `Plugins/iOS/SDK/` |
| Desktop (Windows x64) | [DesktopDependencyVersion.json][desktop-dependency-version-json] | `Plugins/Desktop/SDK/Windows/` |
| Desktop (Linux x64) | [DesktopDependencyVersion.json][desktop-dependency-version-json] | `Plugins/Desktop/SDK/Linux/` |
| Desktop (macOS universal) | [DesktopDependencyVersion.json][desktop-dependency-version-json] | `Plugins/Desktop/SDK/macOS/` |

To verify the staged assets offline:

```bash
dd-unity-manage-sdk-dependencies verify
```

### Updating a native SDK version

The `upgrade` command updates the pin selected by `--sdk` (`ios`, `cpp`, or
`android`) to the version supplied through `--version`.

For iOS and C++, this downloads and stages the selected release files and updates
the archive checksums. The command writes the pin only after validation succeeds.

- `--dry-run` validates in a temporary directory without changing the pin or staged SDKs.
- `--force` rechecks the currently pinned version.
- `--allow-transitive-drift` accepts reviewed Kotlin and OkHttp changes for Android.

`NATIVE_SDK_VERSIONS.md` and the changelog are updated by the release flow.

### Android dependencies

The pinned dd-sdk-android version and its artifact IDs are the single source of truth in
[`packages/Datadog.Unity/Editor/Android/AndroidDependencyVersion.json`][android-dependency-version-json].

`DatadogGradlePostProcessor` (an `IPostGenerateGradleAndroidProject` hook) writes
`implementation 'com.datadoghq:dd-sdk-android-{rum,logs,ndk}:<version>'` into the generated
`unityLibrary/build.gradle`, bounded by `// Datadog Dependencies Start` / `// Datadog Dependencies End`
markers. Gradle resolves the transitive dependency graph from `mavenCentral()`, which Unity's own
`settingsTemplate.gradle` already declares — no repository configuration is needed.

Unlike iOS, nothing is vendored into the package: the AARs are referenced by Maven coordinate and
fetched by Gradle at build time, so there is no fetch/stage step and no `Plugins/Android` payload.

For Android, the `upgrade` command checks that the AARs are reachable on Maven Central and checks
the transitive Kotlin and OkHttp dependencies for drift before writing the pin.

## Repository overview

> The following instructions describe how to develop and test changes to the Datadog Unity SDK itself. For instructions on adding Datadog SDK functionality to your own Unity project, see the documentation in the [`DataDog/unity-package`][unity-package] repository.

At a high level, the `dd-sdk-unity` repository is organized like so:

- [`samples/`][samples]: Unity projects used for running tests and showcasing example usage.
- [`test_scaffolds/`][test-scaffolds]: Additional Unity projects used to test compatibility with a wider range of Unity versions.
- [`tools/dd_sdk_unity/mock_server/`][mock-server]: Flask app used by integration tests to record HTTP requests sent by the SDK and validate expected usage.
- [`tools/dd_sdk_unity/scripts/`][scripts]: Scripts used to automate common development tasks.
- [`packages/Datadog.Unity/`][package-root]: The source of the Datadog Unity package, which is deployed to the root of the [`unity-package`][unity-package] repo.

To get started, open `samples/Datadog Sample` in Unity 2022.3, then open the same project in your IDE of choice to begin editing the source of the `Datadog.Unity` package. Each project's `ProjectSettings/ProjectVersion.txt` records its exact Editor version.

[unity-package]: https://github.com/DataDog/unity-package?tab=readme-ov-file#datadog-unity
[samples]: ./samples/
[test-scaffolds]: ./test_scaffolds/
[mock-server]: ./tools/dd_sdk_unity/mock_server/
[scripts]: ./tools/dd_sdk_unity/scripts/
[package-root]: ./packages/Datadog.Unity/

## Commit messages

Use [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/) for
pull request titles and at least one non-merge commit describing the main change
before requesting review:

```text
<type>[optional scope][!]: <description>
```

For example, use `feat(rum): add resource tracking`,
`fix(ios): embed native frameworks`, or `docs: clarify test setup`.

PR titles may begin with an optional Jira issue key, with brackets and/or a colon.
Follow the prefix with a space and the Conventional Commit title. The release
tooling ignores this prefix when classifying the change.

Use `feat:` for features and `fix:` for bug fixes. Use types such as `docs:`,
`test:`, `ci:`, or `chore:` for other changes. Mark breaking changes with `!`
and explain their impact in the PR description.

Use the `infra` scope for Python tooling changes, for example
`fix(infra): handle missing test results`.

The release tooling groups related PRs and uses their titles and descriptions to
generate changelog entries. Use the title to identify the change and its type,
and the description to explain user-visible behavior and any migration steps.

Review follow-up commits can use descriptive subjects without this format. The
Conventional Commit does not need to be the last commit. For squash merges, ensure the
resulting commit subject also uses the format; the PR title can supply it.

Leave changelog entries to the release workflow.

## Documentation and comments

Keep documentation concise and describe how the code currently works. Put
contributor workflows in this guide, SDK usage in the package documentation,
and public API contracts in C# XML documentation. Use `<see cref="..."/>` to
link API symbols.

Comments should briefly explain behavior, intent, or a constraint that is not
obvious from the code. Avoid restating the code or narrating its history with
phrases such as "previously X, now Y" or "no longer does X". Describe changes
and their rationale in the PR description.

State behavior directly. Mention an alternative approach only when it explains
a deliberate deviation from an obvious or standard approach. Document unsupported
platforms, API limitations, and other constraints that callers need to use the SDK
correctly.

## Running tests locally

The Datadog SDK includes a suite of tests in [`packages/Datadog.Unity/Tests`][test-src]. All significant code changes to the SDK must have adequate test coverage.

When you open a pull request, your changes are validated exhaustively against our CI pipeline. As you work, though, it's helpful to run tests locally as well.

[test-src]: ./packages/Datadog.Unity/Tests/

### Python checks

With the Python tooling environment activated, run these checks from the repository
root to lint, type-check, and test the Python tools:

```bash
ruff check
ty check
pytest
```

### Unity versions

The minimum supported Unity Editor version is 2022.3 LTS. Datadog tests against the following versions:

| Test Suite                             | Unity Project                              | Unity Version |
|----------------------------------------|--------------------------------------------|---------------|
| [`unit_test`][unit-test]               | [`samples/Datadog Sample`][datadog-sample] | Unity 2022.3  |
| [`unit_test`][unit-test]               | [`test_scaffolds/6000 LTS`][scaffold-6000] | Unity 6000.2  |
| [`integration_test`][integration-test] | [`samples/Datadog Sample`][datadog-sample] | Unity 2022.3  |

Our test scripts use the [Unity CLI][unity-cli] binary to locate and manage installed versions of the Unity Editor. If a test script is unable to locate the required version of the editor, it exits with an error.

To install the latest release of a specific editor version, along with all required components for testing the Datadog SDK, you can use the [`install_unity`][install-unity] script:

```bash
# Install Unity 2022.3 and its required iOS/Android/WebGL modules through Unity CLI
dd-unity-install-unity 2022.3
```

[unit-test]: ./tools/dd_sdk_unity/scripts/unit_test.py
[integration-test]: ./tools/dd_sdk_unity/scripts/integration_test.py
[install-unity]: ./tools/dd_sdk_unity/scripts/install_unity.py
[datadog-sample]: ./samples/Datadog%20Sample/
[demo-data]: ./samples/Demo%20Data/
[scaffold-6000]: ./test_scaffolds/6000%20LTS/
[tests-src]: ./packages/Datadog.Unity/Tests/

### Unit tests

The [`unit_test`][unit-test] script runs all tests except for those in the `Integration` namespace.

```bash
# Run Datadog SDK unit tests against the default 'Datadog Sample' project, with Unity 2022
dd-unity-unit-test

# Run the same tests in the '6000 LTS' project, with any version of Unity 6
dd-unity-unit-test --project 'test_scaffolds/6000 LTS' --unity-version 6000
```

When you run any of these commands from the root of this repository, the script locates the appropriate version of the Unity Editor, then boots a headless instance of that editor. That editor instance runs `EditMode` tests, then `PlayMode` tests, and then it exits.

**Note**: If you already have the target project open in Unity, test scripts will fail to run, as Unity does not permit the same project to be open in multiple editor instances. If you wish to run unit tests without closing the editor, you can run them directly through (`Window` &rarr; `General` &rarr; `Test Runner`).

Unit test results are written in JUnit format to `unit-test-<mode>.xml`. If all tests pass, the script will exit with a status code of 0.

### Integration tests

Before running integration tests, close the target project in the Editor and make sure the test device can reach your computer's LAN address on port 5100. These commands use `samples/Datadog Sample` with Unity 2022.3:

```bash
# Run integration tests on Android, using an AVD
dd-unity-integration-test --platform android

# Run integration tests on an iOS Simulator
dd-unity-integration-test --platform ios --target simulator

# Run integration tests on iOS, using a physically-connected iPhone
dd-unity-integration-test --platform ios --target device

# Run integration tests in headless Chrome
dd-unity-integration-test --platform webgl

# Run integration tests in a standalone macOS player
dd-unity-integration-test --platform macos

# Run integration tests in a standalone Linux x64 player (on Linux)
dd-unity-integration-test --platform linux
```

As with the unit test script, these commands launch the Unity Editor in headless mode to invoke the tests, but the integration test script also performs some additional setup:

- It launches a mock server that records incoming SDK requests so the tests can inspect and validate them.
- It configures the project's Datadog Settings to use that server and enable the features under test.
- It runs the tests on the target player, exercising the underlying SDKs.

Use `--project` and `--unity-version` to select another project and Editor.

Results are written to `integration-test-<platform>.xml` in JUnit format, with logs alongside them. Mock-server logs are under the project's `Library/DatadogIntegrationTests/` directory.

Write integration tests as `[Test]` methods returning `async Task`. Inherit
[`IntegrationTestBase`][integration-test-base] and use the `integration` category.

[integration-test-base]: ./packages/Datadog.Unity/Tests/Integration/IntegrationTestBase.cs

#### Linux desktop prerequisites

Use an x86_64 Linux host with Unity 2022.3 and Linux IL2CPP Build Support,
Python 3.14, and the repository's Python tooling. Install the Editor and module
with `dd-unity-install-unity 2022.3 --modules linux-il2cpp`. Configure a Unity
license for the user running the tests; CI uses the same floating-license
configuration as Android.

Install the Editor and player runtime libraries plus the C++ build tools listed
in `ci/Dockerfile.gitlab`. The player needs an X display even though the Editor
runs with `-nographics`. On a headless host, install Xvfb, xauth, and Mesa's
software renderer, then run:

```bash
dd-unity-manage-sdk-dependencies stage --platform linux
xvfb-run -a -s "-screen 0 1280x720x24" dd-unity-integration-test --platform linux
```

The integration runner adds the mock server host to `NO_PROXY` and `no_proxy`
for the test run, preserving existing exclusions and restoring them afterward.

The staged C++ SDK supports Linux x64. Linux ARM players leave the SDK disabled.
Feature flag tests run on desktop. SDK telemetry tests are excluded on desktop;
RUM resource and error APIs are not implemented on desktop, and their integration
tests remain enabled. Expect those tests to fail until the APIs are implemented.
The Linux CI job uses the separate desktop image on an `arch:amd64` runner with
Xvfb and is allowed to fail while these desktop coverage gaps remain.

#### Running integration tests through Editor

To build an integration test player manually from Unity's Test Runner, install the
repository's Python tooling first (see [Python tooling](#python-tooling)).
The integration test setup starts the mock server automatically, reusing it if it is
already running. You can also start it from **Datadog > Mock Server > Start** in the
Unity Editor.

For Android, Editor test setup uses your Android SDK. The Editor uses an already running device or starts the default emulator.
When the test run finishes or fails, or the Editor closes, the Editor stops the emulator it
started.

If Android tests lose connection to the player or mock server, disable **Kill external
ADB instances** in Unity's **Preferences > External Tools**. This prevents Unity from
terminating the ADB server shared with Rider or other Android tools. This preference
applies to your user across projects on this machine.

Run the integration tests on the target player. The mock server stays available
after the run for debugging. Use **Datadog > Mock Server > Inspect Requests** to
inspect recorded requests in your browser. When finished, use **Datadog > Mock Server > Stop**.

#### Managing the mock server

Integration tests start the mock server automatically. To start it separately from
a terminal, run this command from the repository root:

```bash
dd-unity-integration-test-setup start --project 'samples/Datadog Sample'
```

This starts or reuses the server on port 5100. When finished, stop it with:

```bash
dd-unity-integration-test-setup stop --project 'samples/Datadog Sample'
```
