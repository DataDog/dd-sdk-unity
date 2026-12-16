// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using Datadog.Unity.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace Datadog.Unity.Rum
{
    /// <summary>
    /// DatadogTrackedWebRequest is a wrapper around <see cref="UnityWebRequest"/> that allows us to track the request.
    /// </summary>
    public class DatadogTrackedWebRequest : IDisposable
    {
        private readonly UnityWebRequest _innerRequest;

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public DatadogTrackedWebRequest()
        {
            _innerRequest = new UnityWebRequest();
        }

        ~DatadogTrackedWebRequest()
        {
            _innerRequest?.Dispose();
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="DatadogTrackedWebRequest"/> class.
        /// Create a DatadogTrackedWebRequest from an existing <see cref="UnityWebRequest"/>. To ensure that this
        /// functions properly, the DatadogTrackedWebRequest should be created before any operations
        /// are performed on the wrapped request, and the wrapped request should not be used after.
        /// </summary>
        /// <param name="webRequest">The request to wrap.</param>
        public DatadogTrackedWebRequest(UnityWebRequest webRequest)
        {
            _innerRequest = webRequest;
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public DatadogTrackedWebRequest(string url)
            : this(new UnityWebRequest(url))
        {
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public DatadogTrackedWebRequest(Uri uri)
            : this(new UnityWebRequest(uri))
        {
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public DatadogTrackedWebRequest(string url, string method)
            : this(new UnityWebRequest(url, method))
        {
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public DatadogTrackedWebRequest(Uri uri, string method)
            : this(new UnityWebRequest(uri, method))
        {
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public DatadogTrackedWebRequest(string url, string method, DownloadHandler downloadHandler, UploadHandler uploadHandler)
            : this(new UnityWebRequest(url, method, downloadHandler, uploadHandler))
        {
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public DatadogTrackedWebRequest(Uri uri, string method, DownloadHandler downloadHandler, UploadHandler uploadHandler)
            : this(new UnityWebRequest(uri, method, downloadHandler, uploadHandler))
        {
        }

        public UnityWebRequest innerRequest => _innerRequest;

        /// <remarks>
        /// Must be set from Unity's main thread.
        /// </remarks>
        public CertificateHandler certificateHandler
        {
            get => _innerRequest.certificateHandler;
            set => _innerRequest.certificateHandler = value;
        }

        public bool disposeCertificateHandlerOnDispose
        {
            get => _innerRequest.disposeCertificateHandlerOnDispose;
            set => _innerRequest.disposeCertificateHandlerOnDispose = value;
        }

        public bool disposeDownloadHandlerOnDispose
        {
            get => _innerRequest.disposeDownloadHandlerOnDispose;
            set => _innerRequest.disposeDownloadHandlerOnDispose = value;
        }

        public bool disposeUploadHandlerOnDispose
        {
            get => _innerRequest.disposeUploadHandlerOnDispose;
            set => _innerRequest.disposeUploadHandlerOnDispose = value;
        }

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public ulong downloadedBytes => _innerRequest.downloadedBytes;

        /// <remarks>
        /// Must be set from Unity's main thread.
        /// </remarks>
        public DownloadHandler downloadHandler
        {
            get => _innerRequest.downloadHandler;
            set => _innerRequest.downloadHandler = value;
        }

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public float downloadProgress => _innerRequest.downloadProgress;

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public string error => _innerRequest.error;

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public bool isDone => _innerRequest.isDone;

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public bool isModifiable => _innerRequest.isModifiable;

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public string method
        {
            get => _innerRequest.method;
            set => _innerRequest.method = value;
        }

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public int redirectLimit
        {
            get => _innerRequest.redirectLimit;
            set => _innerRequest.redirectLimit = value;
        }

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public long responseCode => _innerRequest.responseCode;

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public UnityWebRequest.Result result => _innerRequest.result;

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public int timeout
        {
            get => _innerRequest.timeout;
            set => _innerRequest.timeout = value;
        }

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public ulong uploadedBytes => _innerRequest.uploadedBytes;

        /// <remarks>
        /// Must be set from Unity's main thread.
        /// </remarks>
        public UploadHandler uploadHandler
        {
            get => _innerRequest.uploadHandler;
            set => _innerRequest.uploadHandler = value;
        }

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public float uploadProgress => _innerRequest.uploadProgress;

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public string url
        {
            get => _innerRequest.url;
            set => _innerRequest.url = value;
        }

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public Uri uri
        {
            get => _innerRequest.uri;
            set => _innerRequest.uri = value;
        }

        /// <remarks>
        /// Must be accessed from Unity's main thread.
        /// </remarks>
        public bool useHttpContinue
        {
            get => _innerRequest.useHttpContinue;
            set => _innerRequest.useHttpContinue = value;
        }

        public void Abort()
        {
            _innerRequest.Abort();
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public UnityWebRequestAsyncOperation SendWebRequest()
        {
#if UNITY_WEBGL
            // The browser SDK takes care of tracing requests for us, as UnityWebRequest uses fetch under the hood,
            // so we can just directly pass through this call without any additional logic
            return _innerRequest.SendWebRequest();
#else
            // Determine if the request we're about to send should have tracing headers injected
            var trackingHelper = DatadogSdk.Instance.ResourceTrackingHelper;
            var tracingHeaderType = trackingHelper?.HeaderTypesForHost(_innerRequest.uri) ?? TracingHeaderType.None;

            // Generate a RUM key, i.e. a globally unique value to identify this request as a "resource" in RUM:
            // so long as this value is non-null, our request corresponds to a RUM resource and should be tracked
            // as such
            var rumKey = Guid.NewGuid().ToString();

#if UNITY_STANDALONE
            // TODO(RUM-18133): Capture headers through the C++ resource header APIs once available.
            ResourceHeaderFilter headerFilter = null;
#else
            var headerFilter = trackingHelper?.HeaderFilter;
#endif
            var internalLogger = DatadogSdk.Instance.InternalLogger;
            Dictionary<string, object> requestHeaders = null;

            // Preprocess the request before sending it, handling errors gracefully
            try
            {
                // Inject tracing headers into the underlying HTTP request if needed
                Dictionary<string, object> attributes = null;
                if (tracingHeaderType != TracingHeaderType.None && trackingHelper != null)
                {
                    var context = trackingHelper.GenerateTraceContext();
                    attributes = trackingHelper.GenerateDatadogAttributes(context);
                    var headers = trackingHelper.GenerateTracingHeaders(context, tracingHeaderType);
                    foreach (var header in headers)
                    {
                        SetRequestHeader(header.Key, header.Value);
                    }
                }

                requestHeaders = CaptureRequestHeaders(headerFilter, internalLogger);

                // Begin a RUM "resource" to track this request in the context of the current RUM view
                DatadogSdk.Instance.Rum.StartResource(
                    rumKey,
                    EnumHelpers.HttpMethodFromString(_innerRequest.method),
                    _innerRequest.url,
                    attributes);
            }
            catch (Exception e)
            {
                // If we failed to start a RUM resource, clear the RUM key to abort any further tracking
                DatadogSdk.Instance.InternalLogger?.TelemetryError("Error starting RUM resource.", e);
                rumKey = null;
            }

            // Use Unity's implementation to send the underlying HTTP request, register our own on-complete
            // callback, and return the resulting AsyncOperation to the caller
            var operation = _innerRequest.SendWebRequest();
            operation.completed += (op) =>
            {
                // If we started a RUM resource for this request, attempt to record that it's now stopped
                if (rumKey != null)
                {
                    try
                    {
                        switch (result)
                        {
                            case UnityWebRequest.Result.Success:
                            case UnityWebRequest.Result.ProtocolError:
                                // ProtocolError indicates a valid response with an error-level HTTP status code:
                                // we consider a RUM resource completed successfully as long as it got a valid response
                                var contentType = GetResponseHeader("content-type");
                                DatadogSdk.Instance.Rum.StopResource(
                                    rumKey,
                                    EnumHelpers.ResourceTypeFromContentType(contentType),
                                    (int)responseCode,
                                    (long)downloadedBytes,
                                    CreateHeaderAttributes(requestHeaders, headerFilter, internalLogger));
                                break;
                            case UnityWebRequest.Result.ConnectionError:
                            case UnityWebRequest.Result.DataProcessingError:
                                // We did not get a valid response; stop the resource and record error details
                                DatadogSdk.Instance.Rum.StopResourceWithError(rumKey, result.ToString(), error);
                                break;
                            default:
                                DatadogSdk.Instance.InternalLogger.TelemetryError(
                                    $"Unexpected result from UnityWebRequest: {result}", null);
                                break;
                        }
                    }
                    catch (NullReferenceException)
                    {
                        // If any attempt to access underlying request state resulted in NullReferenceException, it's
                        // likely that this request was disposed before the operation completed: this is not a
                        // telemetry error, but we should stop the resource
                        DatadogSdk.Instance.Rum.StopResourceWithError(rumKey, "RequestDisposed", "Web request was disposed before the operation completed.");
                    }
                    catch (Exception e)
                    {
                        // Any other unhandled error should be reported as an internal telemetry error
                        DatadogSdk.Instance.InternalLogger?.TelemetryError("Error stopping RUM resource.", e);
                    }
                }
            };

            return operation;
#endif
        }

        /// <summary>
        /// Reads the request headers selected by <paramref name="filter"/>. UnityWebRequest cannot list its request
        /// headers, so every wanted header is read by name from the wrapped request, which also covers headers set
        /// before the request was wrapped.
        /// </summary>
        internal Dictionary<string, object> CaptureRequestHeaders(ResourceHeaderFilter filter, IInternalLogger logger)
        {
            if (filter == null || !filter.IsEnabled)
            {
                return null;
            }

            return filter.FilterRequestHeaders(name =>
            {
                var value = _innerRequest.GetRequestHeader(name);

                // The content type of an upload is usually set on the upload handler, not as a request header
                if (string.IsNullOrEmpty(value) && name == "content-type")
                {
                    value = _innerRequest.uploadHandler?.contentType;
                }

                return value;
            }, logger);
        }

        /// <summary>
        /// Builds the internal attributes which carry the captured headers to the native SDKs. Response headers
        /// are read now, as they are only available once the request has completed.
        /// </summary>
        private Dictionary<string, object> CreateHeaderAttributes(Dictionary<string, object> requestHeaders, ResourceHeaderFilter filter, IInternalLogger logger)
        {
            if (filter == null || !filter.IsEnabled)
            {
                return null;
            }

            var attributes = new Dictionary<string, object>();
            if (requestHeaders != null)
            {
                attributes[ResourceHeaderFilter.RequestHeadersAttribute] = requestHeaders;
            }

            var responseHeaders = filter.FilterResponseHeaders(_innerRequest.GetResponseHeaders(), logger);
            if (responseHeaders != null)
            {
                attributes[ResourceHeaderFilter.ResponseHeadersAttribute] = responseHeaders;
            }

            return attributes.Count > 0 ? attributes : null;
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public string GetRequestHeader(string name)
        {
            return _innerRequest.GetRequestHeader(name);
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public void SetRequestHeader(string name, string value)
        {
            _innerRequest.SetRequestHeader(name, value);
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public string GetResponseHeader(string name)
        {
            return _innerRequest.GetResponseHeader(name);
        }

        public void Dispose()
        {
            _innerRequest?.Dispose();
            GC.SuppressFinalize(this);
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public static DatadogTrackedWebRequest Delete(string url)
        {
            return new DatadogTrackedWebRequest(UnityWebRequest.Delete(url));
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public static DatadogTrackedWebRequest Delete(Uri uri)
        {
            return new DatadogTrackedWebRequest(UnityWebRequest.Delete(uri));
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public static DatadogTrackedWebRequest Get(string url)
        {
            return new DatadogTrackedWebRequest(UnityWebRequest.Get(url));
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public static DatadogTrackedWebRequest Get(Uri uri)
        {
            return new DatadogTrackedWebRequest(UnityWebRequest.Get(uri));
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public static DatadogTrackedWebRequest Head(string url)
        {
            return new DatadogTrackedWebRequest(UnityWebRequest.Head(url));
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public static DatadogTrackedWebRequest Head(Uri uri)
        {
            return new DatadogTrackedWebRequest(UnityWebRequest.Head(uri));
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public static DatadogTrackedWebRequest Post(string url, string postData, string contentType)
        {
            return new DatadogTrackedWebRequest(UnityWebRequest.Post(url, postData, contentType));
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public static DatadogTrackedWebRequest Post(Uri uri, string postData, string contentType)
        {
            return new DatadogTrackedWebRequest(UnityWebRequest.Post(uri, postData, contentType));
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public static DatadogTrackedWebRequest PostWwwForm(string url, string form)
        {
            return new DatadogTrackedWebRequest(UnityWebRequest.PostWwwForm(url, form));
        }

        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public static DatadogTrackedWebRequest PostWwwForm(Uri uri, string form)
        {
            return new DatadogTrackedWebRequest(UnityWebRequest.PostWwwForm(uri, form));
        }
    }
}
