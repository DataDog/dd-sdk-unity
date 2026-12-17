# Change Log

## 2.0.0

### Breaking Changes

- `SetUserInfo` now requires a non-null `id`. Null IDs are rejected with a warning, and empty IDs leave the current user unchanged. Use `ClearUserInfo()` to clear identity and custom attributes.
- Empty user names and emails are omitted. Extra-info keys `id`, `name`, `email`, and `anonymous_id` are ignored.
- The minimum iOS deployment target is now 15.0.
- WebGL no longer records browser clicks as automatic RUM actions or forwards `console.error` to Logs by default; explicitly reported RUM actions and Unity log forwarding remain supported.
- Failed manual WebGL resources now emit both a resource event and a network error; the `StopResource(key, Exception, attributes)` overload, `ResourceTracker` helper, and `DatadogWebGLRum(IDateProvider)` constructor are removed, so use `StopResourceWithError()` instead.
- Request trace sampling is now deterministic per RUM session, using `SessionSampleRate * TraceSampleRate / 100`; requests without a usable session use `TraceSampleRate` alone, and new configurations default to `TraceSampleRate = 100` and `TraceContextInjection = TraceContextInjection.Sampled`.
- On Android, null attributes are emitted as null, string-keyed dictionaries as objects, and other collections as arrays instead of strings; dictionary keys must be strings.
- Implementation-only APIs, including `DatadogSdk.Shutdown()`, `DdFlags.Shutdown()`, and `DatadogConfigurationOptionsExtensions`, are no longer public; use supported SDK facades and obtain flag clients with `DdFlags.Instance.CreateClient()` (omit the name for the default client).
- The public `TraceContext` constructor no longer accepts `parentSpanId`; use `GenerateTraceContext()` to create trace contexts.
- A null or empty `Env` now resolves to `prod` on every platform.

### Features

- Desktop SDKs now support native-backed Logs and RUM, including log attributes, tags, sampling, thresholds, user context, sessions, views, global attributes, feature flags, actions, resources, tracing, and errors. Crash Tracking is not yet available.
- Unity projects no longer need EDM4U to integrate the native SDKs.
- You can configure and initialize the SDK programmatically with `DatadogSdk.Initialize()` after asynchronous setup; configuration scripts and an optional callback apply to a runtime copy, and scene tracking starts for an already-loaded scene when enabled.
- RUM resources tracked through `UnityWebRequest` can now capture request and response headers with `TrackResourceHeaders`, `CustomResourceHeaders`, and `IncludeDefaultHeaders`; sensitive headers are excluded, capture is limited by per-direction count and size budgets, and WebGL capture follows browser and CORS restrictions.
- `FlagsConfiguration` now accepts a `FlagSelection` to request flags matching selected tags or key patterns, reducing the flags loaded; invalid or unsupported selections fall back to loading all flags.
- Flag details now expose `AllocationKey` and `Metadata`, including a non-empty allocation key when provided; OpenFeature flag metadata also includes these values.
- WebGL now supports the `StartAction` and `StopAction` lifecycle, including action attributes.
- Added `RumUserActionType.Click` is now available to record clicks.
- You can configure RUM performance timeseries to collect dense memory and CPU sampling events.
- `RumHttpMethod` now supports CONNECT, OPTIONS, and TRACE for resource tracking; unknown methods default to GET.
- The Unity package now includes the C++ SDK shared libraries for Windows and Linux x64, plus universal macOS libraries.

### Fixes

- SDK JSON serialization and deserialization are no longer affected by application-wide `JsonConvert.DefaultSettings`, preserving SDK field names, enum formats, required defaults, and compact NDJSON output.
- WebGL startup and SDK calls now recover when Browser RUM or Logs is unavailable, so an ad blocker affecting one module no longer prevents the other from running or interrupts gameplay.
- JavaScript bridge exceptions are now contained and reported as warnings, allowing subsequent RUM and logging calls to continue.
- WebGL tracing headers and baggage are now injected only for URLs matching the configured first-party host, port, and subdomains, not URLs that merely contain the hostname in their path.
- Manual WebGL resource events now use the request start time, preserve stop attributes passed through the string error overload, and correctly attribute RUM events around view transitions using browser clocks.
- Logger creation and use are now safely synchronized on iOS, and disposing or collecting a logger releases its registry entry on iOS and WebGL, preventing concurrency issues and stale logger retention.
- Android RUM errors now retain their specified error type when attributes are provided, map custom error sources correctly, and keep generated type metadata out of caller-supplied attributes.
- On iOS, unsigned integer attributes retain their correct values instead of being converted to negative numbers, including when nested in dictionaries or arrays.
- iOS resource errors now retain provided stack traces and no longer report a missing status as `4294967295`.
- B3 propagation no longer emits the obsolete parent-span field and retains trace and span IDs for unsampled requests when injection is set to `TraceContextInjection.All`; generated trace and span IDs also retry zero values.
- Trace sampling on Android continues to use the RUM session ID when the flat `session_id` entry is unavailable.
- Flags evaluations and telemetry now retain their serialized data in IL2CPP player builds, preventing code stripping from removing assignments or event fields.
- Android resource-error events now use the timestamp from when the error occured.
- Browser RUM and Logs now report the Unity SDK version and use the configured telemetry sample rate.
- WebGL Logs now preserve Notice and Critical severities.
- WebGL Logs now deliver fingerprinted errors correctly.
- Default flag assignment requests now use the canonical `compute.ff-cdn` hostname for commercial sites; custom endpoints and the US1-FED endpoint remain unchanged.
- Fixed Android builds on Unity 2022 and older: `androidx.core 1.15.0+` ships Java 21 bytecode that D8 in AGP 7.x cannot process; the Gradle post-processor now pins `androidx.core` to 1.13.1 in the root build.gradle for affected Unity versions.

### Native SDK updates

- iOS SDK: 2.30.1 → [3.23.0](https://github.com/DataDog/dd-sdk-ios/releases/tag/3.23.0).
- Android SDK: 2.26.3 → [3.17.0](https://github.com/DataDog/dd-sdk-android/releases/tag/3.17.0).

## 1.7.1

* Setting `VitalsUpdateFrequency` to `None` now properly takes effect in iOS builds.

## 1.7.0

* Add Feature Flags SDK. Remotely control feature availability in your Unity app using `DdFlags.Enable()`, `IFlagsClient`, and typed flag accessors (`GetBooleanValue`, `GetStringValue`, `GetIntegerValue`, `GetDoubleValue`, `GetObjectValue`). Flags are fetched once per evaluation context and evaluated locally with no network calls at read time.

## 1.6.4

* Fixed a missing `using` statement that could cause Android builds to fail.

## 1.6.3

* Data passed to `AddUserExtraInfo()` is now properly included in Android builds.
* The background worker thread now has extra safeguards to ensure that the SDK will continue to collect data in the event of errors on that thread.

## 1.6.2

* Use of the JankStats API is now fully disabled in Android builds, to guard against crashes triggered by a bug in certain versions of `androidx.metrics`.
* Upgrade Datadog Android SDK to version 2.26.3.

## 1.6.1

* Fix a bug where setting "Vitals Update Frequency" to `None` would not take effect as intended on Android builds.

## 1.6.0

* Add application version to WebGL builds.
* Change SDK `source` to `unity` in WebGL builds.
* Upgrade Datadog iOS SDK to version 2.30.1
  * Add `ddtags` to RUM events.
* Upgrade Datadog Android SDK to version 2.26.1
  * RUM: Move session properties to `ddtags` over query parameters.

## 1.5.1

* Fix an issue that prevented SDK functionality from working properly in WebGL builds.

## 1.5.0

* The "Vitals Update Frequency" option can now be configured in the Datadog Settings UI.
* Android builds will now report frame time metrics to RUM when "Vitals Update Frequency" is enabled.
* Improved WebGL support:
  * Tags can now be added to and removed from specific loggers via `DdLogger.AddTag` and `DdLogger.RemoveTag`.
  * RUM Action types are now reported faithfully in WebGL builds, rather than being reported as `custom`.
  * RUM Resources that are manually tracked via `StartResource` and `StopResource*` are now reported in WebGL builds.
  * WebGL builds now properly evaluate first-party hosts when deciding whether to track HTTP requests.
  * Using `DatadogTrackedWebRequest` in WebGL builds no longer results in duplicate RUM Resources being reported.
* `ResourceTrackingHelper` is now public: if you've elected not to use `DatadogTrackedWebRequest`, this change allows you to manually track your HTTP requests as RUM Resources and inject trace context headers.
* iOS build fixes: `DatadogInitialization.swift` is now rendered properly when crash reporting is disabled; iOS post-build step no longer runs in non-iOS builds on macOS.
* Upgrade Datadog iOS SDK to version 2.30.0
  * Collect battery and locale attributes.
  * Add `accountInfo` property to `DDLogEvent`.
* Upgrade Datadog Android SDK to version 2.26.0
  * RUM: Add battery and display attributes.
  * RUM: Collect `Locale` attributes.
  * RUM: Add accessibility attributes.

## 1.4.4

* Fix an Android build issue that affected Unity 6 versions 6000.0.44 and older.

## 1.4.3

* Fix C# compile errors that affected Android builds.

## 1.4.2

* Add a new `ErrorInfo` class that can be used in place of `Exception` when passing errors to the `DatadogSdk` API.
* Ensure that `LineNumberMappings.json` is consistently written to `${gradleRoot}/symbols` for Android builds.
* Fix a Gradle dependency issue that prevented Android builds from completing on Unity 2022 and older.
* Upgrade External Dependency Manager to `1.2.186`; allow UPM dependency conflicts to be resolved with a `resolutionStrategy` of `highestMinor`.

## 1.4.1

* Fix `NullReferenceException` when a `DatadogTrackedWebRequest` was canceled.
* Add support for the `AP2` Datadog site.
* Upgrade Datadog iOS SDK to version 2.29.0
  * Adds support for AP2 Datacenter.
  * Adds account information configuration.
* Upgrade Datadog Android SDK to version 2.23.0
  * RUM: Add account information into RUM events.
  * Logs: Add Account Information in Logs.
  * Global: Add `AP2` datacenter support.
  * RUM: Report resource with size 0.
  * RUM: Create a new `RumViewScope` when the session is renewed.
  * RUM: Fix effective sample rate calculation for `SessionEndedMetricDispatcher`.
  * Bump Datadog Gradle Plugin to 1.17.0.

## 1.4.0

* Fix compatibility issues (crash) with Unity 6.
* Support Unity 2021 in `DatadogTrackedWebRequest`.
* BREAKING: Send automatically captured errors to RUM instead of Logs.
* Removed snapshot repository in released Android dependencies file.
* Add `null` checking and warning logs in worker proxies to surface potential issues closer to the call site.
* Initial version of WebGl support.
* Updated iOS SDK to 2.28.1
  * Fix race condition during consent change, preventing loss of events recorded on the current thread.
  * Fix sporadic file overwrite during consent change, ensuring event data integrity.
  * Add `addAttributes` and `removeAttributes` APIs.
  * Fix Fatal App Hang Duplicates.
  * Improve feature-to-feature communication performances.
  * Increase RUM batch maximum age to 24hrs.
* Updated Android SDK to 2.22.0
  * Send retry information into RUM data upload requests.
  * Use Java 11 bytecode for public modules.
  * Add warning log when initializing the SDK outside of the main process.
  * Update Gradle to version 8.10.2
  * Update AGP to version 8.8.2.
  * Improvements to the upload mechanism.
  * Make SDK support 16Kb page sizes.

## 1.3.0

* Added an option for detecting non-fatal ANRs on Android.
* Added an option for detecting non-fatal app hangs within a given threshold on iOS.
* Added documentation tooltips to the Datadog Options window (on Labels).
* Added support for file / line mappings in C# exceptions through C# Native Stack Mapping
* Make DatadogWorker's message pools thread safe.
* Stop Resources in DatadogTrackedWebRequest if the underlying UnityWebRequest is Disposed.
* Updated iOS SDK to 2.17.0
  * Memory warnings are now tracked as RUM errors
  * Fix refresh rate vital for variable refresh rate displays
* Updated Android SDK to 2.14.0
  * Increase retry delay on DNS error.
  * Stop upload worker on upload failure
  * Ensure `UploadWorker` uses the SDK instance name.

## 1.2.0

* Add and option to control when trace context headers are injected into web requests (Trace Context Injection).
* Add support for global log attributes, which adds attributes to logs sent from all loggers.
* Add the ability to customize your Service Name from the Datadog Options dialog.
* Update iOS SDK to 2.14.1
  * Add support for Watchdog Terminations tracking in RUM
  * Use #fileID over #filePath as default argument in errors.
  * Fix compilation error in Xcode 16.
  * Update IPHONEOS_DEPLOYMENT_TARGET to 12.0
  * Add support for Fatal App Hangs tracking in RUM
* Update Android SDK to 2.11.0
  * Optimise `BatchFileOrchestator` performance.
  * Use custom naming for threads created inside SDK.
  * Start sending batches immediately after feature is initialized.
  * Add status code in user-facing message in case of UnknownError during batch upload.

## 1.1.3

* Fix `setVerbosity` on Android.

## 1.1.2

* Fix Datadog Site support in iOS.

## 1.1.1

* Allow configuration of Datadog SDK verbosity.
* Isolate Datadog SDKs to Unity framework to prevent certain build errors.

## 1.1.0

* Remove precompiled frameworks in favor of Cocoapod resolution with EDM4U
* Update iOS SDK to 2.9.0
  * Track App Hangs as RUM errors.
* Update Android SDK to 2.9.0

## 1.0.4

* Fix SDK version reporting to Datadog.
* Update Android SDK to 2.6.2
  * Fix a crash when trying to get the frame rate vitals

## 1.0.3

* Update Android to 2.6.1

## 1.0.2

* Update Android to 2.6.0

## 1.0.1

* Update iOS to 2.7.1

## 1.0.0

* Initial release
* Log support with multiple loggers and log interception
* Manual view tracking with `StartView` / `StopView`
* Automatic scene tracking using `SceneManager`
* Automatic resource tracking using `DatadogTrackedWebRequest` wrapper
