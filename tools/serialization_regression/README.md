# Flags request stripping regression

This integration harness builds and launches actual Unity macOS players. A loopback HTTP server captures requests made by the SDK's unchanged `PrecomputeAssignmentsFetcher.Fetch` implementation and validates their JSON:API envelope, environment, synthetic subject, optional targeting attributes and authentication headers.

The probe calls the internal fetcher from its own assembly. `AlwaysLinkAssembly` ensures that the minimal scene includes that assembly; it does not preserve all of its members. It neither accesses the private transport DTOs nor reflects over their members; such access could mask the stripping defect. It uses synthetic values and never contacts a Datadog intake. Only repository NUnit sources are excluded from the generated package, as they are from the published package. Runtime and Editor sources, package dependencies and assembly definitions come from Git.

## Comparison

- `before-disabled`: parent `dfff9861c60b41caea4bdc86ba36683906a73644`, stripping disabled (control).
- `before-high`: same parent, high managed stripping.
- `fixed-high`: fix `a4dac4e842d113fbb81e5b560070d7d690547b81`, high managed stripping.
- `current-high`: checked-out commit, high managed stripping (ongoing regression coverage).

The original fix changes only two files. Each case embeds the complete package from its Git revision. The same generated project, probe, Unity version, JSON dependency and capture assertions are used throughout. Each case tests both absent and populated targeting attributes.

Run from the repository root with Python 3.12 or later:

```sh
python3 tools/serialization_regression/run.py \
  --unity '/Applications/Unity/Hub/Editor/6000.2.15f1/Unity.app/Contents/MacOS/Unity' \
  --output /tmp/unity-flags-stripping-regression
```

The default backend is Mono. This exercises UnityLinker in a built player but is not an IL2CPP test. With the macOS IL2CPP support module installed, select `--backend il2cpp --cases before-high fixed-high current-high` and use a separate output directory. Disabled stripping is not a valid IL2CPP control.

A completed default comparison exits successfully only when the pre-fix high-stripping player sends `{}` for both requests and the fixed and current-source players send valid bodies. If the defect does not reproduce, it exits unsuccessfully and retains the observed requests rather than manufacturing a failure. A build or launch failure is an infrastructure/test-harness failure, not evidence of the SDK defect.

## Artefacts

The output directory contains:

- `results.json`: captured bytes, validation results, exact revisions and fetcher source hashes.
- Per-case `result.json`, `build.log`, `player.log` and `Probe.app`.
- The generated project and its package source, allowing inspection of UnityLinker outputs.

The test establishes build-dependent request serialization behaviour for the tested Unity/backend/stripping combination. It does not establish the cause of any customer's traffic without their SDK and player-build details.

## Licensed CI

The included `ci/serialization-regression.yml` runs a Mono and an IL2CPP job on the repository's existing macOS Tart image using its floating-licence configuration. Both pin Unity 6000.2.15f1. IL2CPP installs the `mac-il2cpp` module and compares `before-high`, `fixed-high` and `current-high`; Mono also runs the disabled-stripping control. The job uses the existing licence and Python setup. All other pipeline jobs retain their existing definitions.

`ci.py` records the resolved Editor installation, Python, macOS and Xcode versions. Jobs retain captured requests and build/player logs for 30 days, including on failure. The generated project and player binaries are omitted from CI artefacts to limit their size. A failing control, missing request, player failure or missing reproduction makes the comparison fail.

The job runs when the Flags runtime, harness or regression job changes. The checked-out source must pass alongside the fixed historical control. The runtime package is not modified by the test commit.

The normal NUnit integration suite already asserts request shape through `IntegrationTestBase`. This release-player comparison deliberately builds with `BuildOptions.None`, without NUnit or the Test Runner, to exercise managed stripping without test-assembly preservation changing the result. Its loopback capture server is confined to the generated macOS player. It complements the repository runners rather than replacing their platform suites.
