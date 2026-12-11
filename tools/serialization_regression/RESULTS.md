# Verified result — 2026-12-11

The pre-fix request-body defect reproduced in real Unity players, and the original preservation fix corrected it.

Environment: Unity 6000.2.15f1 (0707b6d1e918), macOS ARM64, Mono scripting backend, Newtonsoft.Json Unity package 3.2.1. Non-development players used the SDK runtime sources from the revisions below and the same test bootstrap and HTTP capture server.

| Revision | Managed stripping | Context without attributes | Context with attributes |
| --- | --- | --- | --- |
| Parent `dfff9861c60b41caea4bdc86ba36683906a73644` | Disabled | Valid JSON:API body, 175 bytes | Valid JSON:API body, 217 bytes |
| Same parent | High | `{}`, 2 bytes; HTTP 400 | `{}`, 2 bytes; HTTP 400 |
| Fix `a4dac4e842d113fbb81e5b560070d7d690547b81` | High | Valid JSON:API body, 175 bytes | Valid JSON:API body, 217 bytes |

All three players exited normally. The comparison command exited 0 because it observed the expected failure before the fix and valid request bodies after the fix. The capture server returned 400 for invalid requests and 200 for valid ones. The HTTP responses were synthetic; no production service was called.

The preservation fix changes only `PrecomputeAssignmentsFetcher.cs` and `EvpTelemetrySender.cs`. The fetcher source hash was identical between the two parent cases; exact hashes and captured request bodies are recorded in [evidence/results.json](evidence/results.json).

## Scope and remaining unknowns

This confirms that managed stripping can cause the unmodified SDK to send the exact two-byte `{}` symptom, and that the existing preservation fix prevents it in the tested configuration. Both contexts used valid, populated synthetic targeting keys and a valid environment.

This is not an IL2CPP run. The installed macOS player modules support Mono only. The harness accepts `--backend il2cpp` for a machine with the requisite support module. The first Unity 2022.3 attempt was blocked by licensing; Unity 6000.2 successfully built and ran the final matrix.

This result does not identify the cause of the customer's traffic without their exact SDK and build configuration. It does not test application-wide Json.NET settings or establish that the later JSON isolation change is needed for this particular symptom.

## Files

- Harness: [run.py](run.py), [BuildFlagsProbe.cs](BuildFlagsProbe.cs), [FlagsRequestProbe.cs](FlagsRequestProbe.cs).
- Durable raw observations: [evidence/results.json](evidence/results.json).
- Built players, full logs and generated project: `/tmp/unity-flags-stripping-regression-20261211` (temporary build output).
