// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Datadog.Unity.Rum;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using UnityEngine.Networking;
#endif
using Debug = UnityEngine.Debug;

namespace Datadog.Unity.SymbolicationCapture
{
    // Added only to the generated capture scene. Sidecars are diagnostics, never SDK events.
    public sealed class SymbolicationCaptureProbe : MonoBehaviour
    {
        public string BuildBackend;
        public string BuildCaptureId;
        public string BuildSourceRevision;
        public string BuildEndpoint = "http://127.0.0.1:5100";
        public string BuildMode = "managed";
        public float BuildWaitSeconds = 15f;

        private ProbeRecord _record;
        private string _recordPath;
        private string _endpoint;

        private IEnumerator Start()
        {
            Application.runInBackground = true;
            var captureId = ReadSetting("DD_UNITY_CAPTURE_ID", BuildCaptureId + "-" + Guid.NewGuid().ToString("N"));
            var directory = ReadSetting("DD_UNITY_CAPTURE_DIR", Path.Combine(Application.persistentDataPath,
                "SymbolicationCapture", Guid.NewGuid().ToString("N")));
            if (string.IsNullOrEmpty(directory) || !Path.IsPathRooted(directory))
            {
                Debug.LogError("Set DD_UNITY_CAPTURE_DIR to an absolute local evidence directory.");
                Application.Quit(2);
                yield break;
            }

            Directory.CreateDirectory(directory);
            _recordPath = Path.Combine(directory, "runtime-diagnostics.json");
            if (File.Exists(_recordPath))
            {
                Debug.LogError("Capture directory already contains runtime-diagnostics.json; use a fresh directory.");
                Application.Quit(2);
                yield break;
            }

            _record = new ProbeRecord
            {
                captureId = captureId,
                buildCaptureId = BuildCaptureId,
                backend = BuildBackend,
                sourceRevision = BuildSourceRevision,
                sdkVersion = DatadogSdk.SdkVersion,
                unityVersion = Application.unityVersion,
                buildGuid = Application.buildGUID,
                companyName = Application.companyName,
                productName = Application.productName,
                bundleIdentifier = Application.identifier,
                platform = Application.platform.ToString(),
                operatingSystem = SystemInfo.operatingSystem,
                processorType = SystemInfo.processorType,
                pointerSize = IntPtr.Size,
                runtimeVersion = Environment.Version.ToString(),
                coreLibrary = typeof(object).Assembly.FullName,
                persistentDataPath = Application.persistentDataPath,
                diagnosticPath = _recordPath,
                development = Debug.isDebugBuild,
                startedAtUtc = DateTime.UtcNow.ToString("O"),
                mode = ReadSetting("DD_UNITY_CAPTURE_MODE", BuildMode),
                previousCaptureId = ReadSetting("DD_UNITY_CAPTURE_PREVIOUS_ID", null),
                status = "started",
            };
            Save();

            try
            {
                if (Application.isEditor || Debug.isDebugBuild)
                {
                    throw new InvalidOperationException("This probe requires an ordinary release player.");
                }

                if (_record.mode != "managed" && _record.mode != "native-crash" && _record.mode != "relaunch"
                    && _record.mode != "managed-fatal")
                {
                    throw new InvalidOperationException("Capture mode must be managed, native-crash, managed-fatal or relaunch.");
                }

                if (_record.mode == "managed-fatal" && BuildBackend != "Mono2x" && BuildBackend != "CoreCLR")
                {
                    throw new InvalidOperationException("managed-fatal is restricted to standalone Mono/CoreCLR players.");
                }
#if UNITY_WEBGL && !UNITY_EDITOR
                if (_record.mode != "managed" && _record.mode != "relaunch")
                {
                    throw new InvalidOperationException("WebGL currently captures managed errors only; JS/Wasm traps are separate investigation cases.");
                }
#endif

                InitializeSdk();
            }
            catch (Exception exception)
            {
                Fail(exception);
                yield break;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            _record.status = "waiting_for_browser_rum";
            Save();
            var readyDeadline = Time.realtimeSinceStartup + 30f;
            while (SymbolicationCapture_RumReady() == 0 && Time.realtimeSinceStartup < readyDeadline)
            {
                yield return null;
            }

            if (SymbolicationCapture_RumReady() == 0)
            {
                Fail(new TimeoutException("Browser DD_RUM.getInternalContext did not become available within 30 seconds."));
                yield break;
            }

            _record.browserRumReady = true;
            Save();
#endif

            try
            {
                CaptureException("AE", CatchException(captureId + "/AE"), false);
                CaptureSuppliedStack(captureId + "/AS");
                CaptureNativeSuppliedStack(captureId + "/AS-native");
                CaptureException("AU", CatchException(captureId + "/AU"), true);
                CaptureException("nested", CatchNestedException(captureId + "/nested"), false, false);
            }
            catch (Exception exception)
            {
                Fail(exception);
                yield break;
            }

            var asyncException = CatchAsyncException(captureId + "/async");
            while (!asyncException.IsCompleted)
            {
                yield return null;
            }

            try
            {
                CaptureException("async", asyncException.GetAwaiter().GetResult(), false, false);
                _record.status = "diagnostics_captured_waiting_for_transport";
                Save();
            }
            catch (Exception exception)
            {
                Fail(exception);
                yield break;
            }

            // The public SDK has no flush API. The server archive establishes actual delivery.
            var waitSeconds = Mathf.Clamp(BuildWaitSeconds, 0f, 120f);
            if (float.TryParse(ReadSetting("DD_UNITY_CAPTURE_WAIT_SECONDS", null), out var requested))
            {
                waitSeconds = Mathf.Clamp(requested, 0f, 120f);
            }

            yield return new WaitForSecondsRealtime(waitSeconds);
            if (_record.mode == "managed-fatal")
            {
                var exception = CatchException(captureId + "/managed_failfast");
                var evidence = DescribeException(exception);
                evidence.scenario = "managed_failfast";
                evidence.submission = "Environment.FailFast(message, exception)";
                _record.exceptions.Add(evidence);
                _record.status = "managed_failfast_requested_process_termination_unverified";
                Save();
#if UNITY_STANDALONE && !ENABLE_IL2CPP && !UNITY_EDITOR
                Environment.FailFast(captureId + "/managed_failfast", exception);
#endif
                Fail(new InvalidOperationException("Environment.FailFast is unavailable or returned without terminating the player."));
                yield break;
            }

            if (_record.mode == "native-crash")
            {
                _record.status = "native_crash_requested_process_termination_unverified";
                Save();
#if (UNITY_STANDALONE || UNITY_IOS) && !UNITY_EDITOR
                UnityEngine.Diagnostics.Utils.ForceCrash(UnityEngine.Diagnostics.ForcedCrashCategory.AccessViolation);
#endif
                Fail(new InvalidOperationException("ForceCrash returned without terminating the player."));
                yield break;
            }

            _record.status = "diagnostics_complete_transport_unverified";
            _record.finishedAtUtc = DateTime.UtcNow.ToString("O");
            Save();
#if UNITY_WEBGL && !UNITY_EDITOR
            yield return ExportWebDiagnostics();
#endif
            Application.Quit(0);
        }

        private void InitializeSdk()
        {
            var endpoint = ReadSetting("DD_UNITY_CAPTURE_ENDPOINT", BuildEndpoint);
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || !uri.IsLoopback
                || (uri.Scheme != "http" && uri.Scheme != "https") || !string.IsNullOrEmpty(uri.UserInfo))
            {
                throw new InvalidOperationException("DD_UNITY_CAPTURE_ENDPOINT must be an explicit loopback mock-server HTTP(S) URL.");
            }

            _endpoint = endpoint.TrimEnd('/');
            _record.captureEndpoint = _endpoint;

            DatadogSdk.Initialize(options =>
            {
                options.Enabled = true;
                options.ClientToken = "symbolication-capture-test-token";
                options.RumApplicationId = "00000000-0000-4000-8000-000000000001";
                options.Env = "symbolication-capture";
                options.ServiceName = "unity-symbolication-capture";
                options.CustomEndpoint = _endpoint;
                options.RumEnabled = true;
                options.BatchSize = BatchSize.Small;
                options.UploadFrequency = UploadFrequency.Frequent;
                options.SessionSampleRate = 100;
                options.TelemetrySampleRate = 0;
                options.AutomaticSceneTracking = false;
                options.ForwardUnityLogs = true;
                options.CrashReportingEnabled = true;
                options.ConfigurationScript = null;
            });

            var sdk = DatadogSdk.Instance;
            var effectiveOptions = ReadField(sdk, "_runtimeOptions") as DatadogConfigurationOptions;
            _record.batchSize = effectiveOptions?.BatchSize.ToString() ?? "unavailable";
            _record.uploadFrequency = effectiveOptions?.UploadFrequency.ToString() ?? "unavailable";
            _record.platformAdapter = ReadType(sdk, "_platform");
            _record.rumFacade = sdk.Rum.GetType().FullName;
            var platform = ReadField(sdk, "_platform");
            var rum = ReadField(platform, "_rum");
            _record.rumAdapterLookup = "SDK platform _rum";
            if (rum == null)
            {
                var processors = ReadField(ReadField(sdk, "_worker"), "_processors") as IDictionary;
                rum = ReadField(processors != null && processors.Contains("rum") ? processors["rum"] : null, "_rum");
                _record.rumAdapterLookup = "SDK worker rum processor _rum";
            }

            _record.rumAdapter = rum?.GetType().FullName ?? "unavailable";
            _record.logHandler = Debug.unityLogger.logHandler.GetType().FullName;
            _record.noOpPlatformObserved = _record.platformAdapter == "Datadog.Unity.DatadogNoOpPlatform";
            _record.noOpRumObserved = _record.rumFacade == "Datadog.Unity.Rum.DdNoOpRum"
                || _record.rumAdapter == "Datadog.Unity.Rum.DdNoOpRum";
            _record.transportObservation = _record.noOpPlatformObserved || _record.noOpRumObserved
                ? "No-op implementation observed; SDK calls do not establish an HTTP event."
                : "Adapter present; only captured server requests establish an HTTP event.";
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            sdk.Rum.StartView(_record.captureId, _record.captureId);
            Save();
        }

        private void CaptureException(string scenario, Exception exception, bool automatic, bool submit = true)
        {
            var evidence = DescribeException(exception);
            evidence.scenario = scenario;
            evidence.submission = submit ? (automatic ? "Debug.LogException" : "Rum.AddError(Exception)") : "diagnostic_only";
            _record.exceptions.Add(evidence);
            Save();
            if (submit)
            {
                if (automatic)
                {
                    Debug.LogException(exception);
                }
                else
                {
                    DatadogSdk.Instance.Rum.AddError(exception, RumErrorSource.Source, Attributes(scenario));
                }

                evidence.callReturned = true;
                Save();
            }
        }

        private void CaptureSuppliedStack(string marker)
        {
            var exception = CatchException(marker);
            var info = new ErrorInfo(exception.GetType().FullName, marker, exception.StackTrace);
            var evidence = DescribeException(exception);
            evidence.scenario = "AS";
            evidence.submission = "Rum.AddError(ErrorInfo with supplied managed stack)";
            evidence.errorInfoHasException = info.Exception != null;
            _record.exceptions.Add(evidence);
            Save();
            DatadogSdk.Instance.Rum.AddError(info, RumErrorSource.Source, Attributes("AS"));
            evidence.callReturned = true;
            Save();
        }

        private Dictionary<string, object> Attributes(string scenario)
        {
            return new Dictionary<string, object>
            {
                { "symbolication.capture_id", _record.captureId },
                { "symbolication.scenario", scenario },
            };
        }

        private void CaptureNativeSuppliedStack(string marker)
        {
            var evidence = new NativeStackRecord
            {
                scenario = "AS-native",
                collector = "libSystem backtrace/backtrace_symbols",
                submission = "Rum.AddError(ErrorInfo with supplied native stack; ordinary capture attributes only)",
                message = marker,
            };
            _record.nativeStacks.Add(evidence);
#if (UNITY_STANDALONE_OSX || UNITY_IOS) && !UNITY_EDITOR
            try
            {
                var frames = new IntPtr[64];
                var count = NativeBacktrace(frames, frames.Length);
                if (count <= 0 || count > frames.Length)
                {
                    throw new InvalidOperationException("Native backtrace returned invalid frame count: " + count);
                }

                var symbols = NativeBacktraceSymbols(frames, count);
                if (symbols == IntPtr.Zero)
                {
                    throw new InvalidOperationException("Native backtrace_symbols returned no symbol buffer.");
                }

                try
                {
                    evidence.symbolLines = new string[count];
                    evidence.frameAddresses = new string[count];
                    for (var i = 0; i < count; i++)
                    {
                        evidence.symbolLines[i] = Marshal.PtrToStringAnsi(Marshal.ReadIntPtr(symbols, i * IntPtr.Size));
                        evidence.frameAddresses[i] = "0x" + frames[i].ToInt64().ToString("x16");
                    }
                }
                finally
                {
#if UNITY_IOS
                    // IL2CPP's POSIX FreeHGlobal delegates to free(void*).
                    Marshal.FreeHGlobal(symbols);
#else
                    NativeFree(symbols);
#endif
                }

                evidence.nativeStackTrace = string.Join("\n", evidence.symbolLines);
                var info = new ErrorInfo("NativeBacktrace", marker, evidence.nativeStackTrace);
                evidence.errorInfoHasException = info.Exception != null;
                evidence.status = "native_stack_captured";
                Save();
                DatadogSdk.Instance.Rum.AddError(info, RumErrorSource.Source, Attributes("AS-native"));
                evidence.callReturned = true;
            }
            catch (Exception exception)
            {
                evidence.status = "native_stack_collection_or_submission_failed";
                evidence.failure = exception.ToString();
            }
#else
            evidence.status = "collector_unavailable_on_this_platform";
#endif
            Save();
        }

#if (UNITY_STANDALONE_OSX || UNITY_IOS) && !UNITY_EDITOR
#if UNITY_IOS
        private const string AppleSystemLibrary = "__Internal";
#else
        private const string AppleSystemLibrary = "/usr/lib/libSystem.B.dylib";
#endif

        [DllImport(AppleSystemLibrary, EntryPoint = "backtrace", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NativeBacktrace([Out] IntPtr[] buffer, int size);

        [DllImport(AppleSystemLibrary, EntryPoint = "backtrace_symbols", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr NativeBacktraceSymbols([In] IntPtr[] buffer, int size);

#if !UNITY_IOS
        [DllImport(AppleSystemLibrary, EntryPoint = "free", CallingConvention = CallingConvention.Cdecl)]
        private static extern void NativeFree(IntPtr pointer);
#endif
#endif

        private static ExceptionRecord DescribeException(Exception exception)
        {
            var result = new ExceptionRecord
            {
                type = exception.GetType().FullName,
                message = exception.Message,
                exceptionStackTrace = exception.StackTrace,
                exceptionToString = exception.ToString(),
                unityStackTraceUtility = StackTraceUtility.ExtractStringFromException(exception),
                errorInfoHasException = true,
            };
            try
            {
                foreach (var frame in new StackTrace(exception, true).GetFrames() ?? Array.Empty<StackFrame>())
                {
                    var item = new FrameRecord();
                    result.frames.Add(item);
                    try
                    {
                        var method = frame.GetMethod();
                        item.method = method?.ToString();
                        item.declaringType = method?.DeclaringType?.FullName;
                        item.assembly = method?.Module.Assembly.FullName;
                        item.module = method?.Module.Name;
                        item.moduleVersionId = method?.Module.ModuleVersionId.ToString();
                        item.metadataToken = method?.MetadataToken ?? 0;
                        item.ilOffset = frame.GetILOffset();
                        item.nativeOffset = frame.GetNativeOffset();
                        item.file = frame.GetFileName();
                        item.line = frame.GetFileLineNumber();
                        item.column = frame.GetFileColumnNumber();
                    }
                    catch (Exception error)
                    {
                        item.inspectionError = error.GetType().FullName + ": " + error.Message;
                    }
                }
            }
            catch (Exception error)
            {
                result.frameInspectionError = error.GetType().FullName + ": " + error.Message;
            }

            if (exception.InnerException != null)
            {
                result.innerExceptions.Add(DescribeException(exception.InnerException));
            }

            return result;
        }

        private static string ReadType(object instance, string field)
        {
            var value = ReadField(instance, field);
            return value?.GetType().FullName ?? "unavailable";
        }

        private static object ReadField(object instance, string name)
        {
            for (var type = instance?.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    return field.GetValue(instance);
                }
            }

            return null;
        }

        private static string ReadSetting(string name, string fallback)
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            var value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrEmpty(value))
            {
                return value;
            }
#endif
#if UNITY_WEBGL && !UNITY_EDITOR
            if (Uri.TryCreate(Application.absoluteURL, UriKind.Absolute, out var url))
            {
                foreach (var part in url.Query.TrimStart('?').Split('&'))
                {
                    var pair = part.Split(new[] { '=' }, 2);
                    if (pair.Length == 2 && Uri.UnescapeDataString(pair[0]) == name)
                    {
                        return Uri.UnescapeDataString(pair[1].Replace("+", " "));
                    }
                }
            }
#endif
            return fallback;
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern int SymbolicationCapture_RumReady();

        private IEnumerator ExportWebDiagnostics()
        {
            if (string.IsNullOrEmpty(_endpoint))
            {
                _record.diagnosticExportStatus = "console_and_virtual_fs_only_endpoint_unavailable";
            }
            else
            {
                _record.diagnosticExportStatus = "posting_separate_diagnostic_sidecar";
                var json = JsonUtility.ToJson(_record);
                using var request = new UnityWebRequest(_endpoint + "/symbolication-diagnostics", "POST")
                {
                    uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json)),
                    downloadHandler = new DownloadHandlerBuffer(),
                    timeout = 15,
                };
                request.SetRequestHeader("Content-Type", "application/json");
                yield return request.SendWebRequest();
                _record.diagnosticExportStatus = request.result == UnityWebRequest.Result.Success
                    ? "diagnostic_sidecar_posted_not_sdk_payload"
                    : "diagnostic_post_failed_console_and_virtual_fs_retained";
                _record.diagnosticExportError = request.error;
            }

            Save();
            Debug.Log("SYMBOLICATION_DIAGNOSTICS_EXPORT " + JsonUtility.ToJson(_record));
        }
#endif

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Exception CatchException(string marker)
        {
            try
            {
                ThrowGeneric<string>(marker);
                return null;
            }
            catch (Exception exception)
            {
                return exception;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowGeneric<T>(string marker)
        {
            throw new InvalidOperationException(marker + "/" + typeof(T).FullName);
        }

        private static Exception CatchNestedException(string marker)
        {
            try
            {
                throw new ApplicationException(marker + "/outer", CatchException(marker + "/inner"));
            }
            catch (Exception exception)
            {
                return exception;
            }
        }

        private static async Task<Exception> CatchAsyncException(string marker)
        {
            try
            {
                await ThrowAsync(marker);
                return null;
            }
            catch (Exception exception)
            {
                return exception;
            }
        }

        private static async Task ThrowAsync(string marker)
        {
            await Task.Yield();
            ThrowGeneric<int>(marker);
        }

        private void Fail(Exception exception)
        {
            _record.status = "failed";
            _record.failure = exception.ToString();
            Save();
            Debug.LogError("Symbolication capture failed: " + exception);
#if UNITY_WEBGL && !UNITY_EDITOR
            StartCoroutine(ExportWebDiagnostics());
#endif
            Application.Quit(2);
        }

        private void Save()
        {
            var temporary = _recordPath + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(_record, true));
            if (File.Exists(_recordPath))
            {
                File.Delete(_recordPath);
            }

            File.Move(temporary, _recordPath);
        }

        [Serializable]
        private sealed class ProbeRecord
        {
            public string evidenceKind = "local_runtime_diagnostics_not_sdk_payload";
            public string captureId;
            public string buildCaptureId;
            public string backend;
            public string sourceRevision;
            public string sdkVersion;
            public string unityVersion;
            public string buildGuid;
            public string companyName;
            public string productName;
            public string bundleIdentifier;
            public string platform;
            public string operatingSystem;
            public string processorType;
            public int pointerSize;
            public string runtimeVersion;
            public string coreLibrary;
            public string persistentDataPath;
            public string diagnosticPath;
            public string captureEndpoint;
            public bool browserRumReady;
            public string diagnosticExportStatus;
            public string diagnosticExportError;
            public bool development;
            public string startedAtUtc;
            public string mode;
            public string previousCaptureId;
            public string finishedAtUtc;
            public string status;
            public string failure;
            public string platformAdapter;
            public string rumFacade;
            public string rumAdapter;
            public string rumAdapterLookup;
            public string logHandler;
            public bool noOpPlatformObserved;
            public bool noOpRumObserved;
            public string transportObservation;
            public string batchSize;
            public string uploadFrequency;
            public List<ExceptionRecord> exceptions = new();
            public List<NativeStackRecord> nativeStacks = new();
        }

        [Serializable]
        private sealed class NativeStackRecord
        {
            public string scenario;
            public string collector;
            public string submission;
            public string message;
            public string status;
            public string failure;
            public bool errorInfoHasException;
            public bool callReturned;
            public string nativeStackTrace;
            public string[] symbolLines;
            public string[] frameAddresses;
        }

        [Serializable]
        private sealed class ExceptionRecord
        {
            public string scenario;
            public string submission;
            public bool callReturned;
            public bool errorInfoHasException;
            public string type;
            public string message;
            public string exceptionStackTrace;
            public string exceptionToString;
            public string unityStackTraceUtility;
            public string frameInspectionError;
            public List<FrameRecord> frames = new();
            public List<ExceptionRecord> innerExceptions = new();
        }

        [Serializable]
        private sealed class FrameRecord
        {
            public string method;
            public string declaringType;
            public string assembly;
            public string module;
            public string moduleVersionId;
            public int metadataToken;
            public int ilOffset = -1;
            public int nativeOffset = -1;
            public string file;
            public int line;
            public int column;
            public string inspectionError;
        }
    }
}
