// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Datadog.Unity.Rum;
using UnityEngine;

namespace Datadog.Unity.Android
{
    internal class DatadogAndroidRum : IDdRumInternal
    {
        private readonly AndroidJavaObject _rum;
        private readonly DatadogAndroidPlatform _androidPlatform;

        public DatadogAndroidRum(IDatadogPlatform platform, AndroidJavaObject rum)
        {
            _rum = rum;
            _androidPlatform = platform as DatadogAndroidPlatform;
        }

        public void StartView(string key, string name = null, Dictionary<string, object> attributes = null)
        {
            var javaAttributes = DatadogAndroidHelpers.DictionaryToJavaMap(attributes);
            name ??= key;
            _rum.Call("startView", key, name, javaAttributes);
        }

        public void StopView(string key, Dictionary<string, object> attributes = null)
        {
            var javaAttributes = DatadogAndroidHelpers.DictionaryToJavaMap(attributes);
            _rum.Call("stopView", key, javaAttributes);
        }

        public void AddAction(RumUserActionType type, string name, Dictionary<string, object> attributes = null)
        {
            var javaActionType = GetUserActionType(type);
            var javaAttributes = DatadogAndroidHelpers.DictionaryToJavaMap(attributes);

            _rum.Call("addAction", javaActionType, name, javaAttributes);
        }

        public void StartAction(RumUserActionType type, string name, Dictionary<string, object> attributes = null)
        {
            var javaActionType = GetUserActionType(type);
            var javaAttributes = DatadogAndroidHelpers.DictionaryToJavaMap(attributes);

            _rum.Call("startAction", javaActionType, name, javaAttributes);
        }

        public void StopAction(RumUserActionType type, string name, Dictionary<string, object> attributes = null)
        {
            var javaActionType = GetUserActionType(type);
            var javaAttributes = DatadogAndroidHelpers.DictionaryToJavaMap(attributes);

            _rum.Call("stopAction", javaActionType, name, javaAttributes);
        }

        public void AddError(ErrorInfo error, RumErrorSource source, Dictionary<string, object> attributes = null)
        {
            var message = error?.Message;
            var stack = error?.StackTrace;

            // dd-sdk-android's `addErrorWithStacktrace` function does not accept a string `errorType` parameter:
            // it instead stashes error type in a specially-named '_dd.error_type' attribute: if we have an error
            // type and it doesn't conflict with an existing value in the attributes, add it
            const string INTERNAL_ERROR_TYPE_ATTRIBUTE_NAME = "_dd.error_type";
            if (!string.IsNullOrEmpty(error?.Type) && attributes?.ContainsKey(INTERNAL_ERROR_TYPE_ATTRIBUTE_NAME) != true)
            {
                // Keep the generated carrier out of the caller's reusable attributes.
                attributes = attributes == null
                    ? new Dictionary<string, object>()
                    : new Dictionary<string, object>(attributes);
                attributes[INTERNAL_ERROR_TYPE_ATTRIBUTE_NAME] = error.Type;
            }

            // Marshal our attributes as a Java map
            var javaAttributes = DatadogAndroidHelpers.DictionaryToJavaMap(attributes);

            // Attempt to resolve a native stack trace via IL2CPP, if applicable
            if (error != null && error.Exception != null)
            {
                var nativeStackTrace = _androidPlatform.GetNativeStack(error.Exception);
                if (nativeStackTrace != null)
                {
                    stack = nativeStackTrace;
                    var nativeErrorSourceAttributeArgs = AndroidJNIHelper.CreateJNIArgArray(
                        new object[]
                        {
                            new AndroidJavaObject("java.lang.String", DatadogSdk.ConfigKeys.ErrorSourceType),
                            new AndroidJavaObject("java.lang.String", "ndk+il2cpp"),
                        });
                    AndroidJNI.CallObjectMethod(
                        javaAttributes.GetRawObject(),
                        DatadogAndroidHelpers.hashMapPutMethodId,
                        nativeErrorSourceAttributeArgs);
                }
            }

            // Make the call to the Android SDK via JNI, supplying null arguments if the caller did not give us a
            // valid error value
            var javaErrorSource = GetErrorSource(source);
            _rum.Call("addErrorWithStacktrace", message, javaErrorSource, stack, javaAttributes);
        }

        public void StartResource(string key, RumHttpMethod httpMethod, string url, Dictionary<string, object> attributes = null)
        {
            var httpMethodString = GetHttpMethod(httpMethod);
            var javaAttributes = DatadogAndroidHelpers.DictionaryToJavaMap(attributes);

            _rum.Call("startResource", key, httpMethodString, url, javaAttributes);
        }

        public void StopResource(string key, RumResourceType kind, int? statusCode = null, long? size = null,
            Dictionary<string, object> attributes = null)
        {
            var javaResourceType = GetResourceType(kind);
            var javaAttributes = DatadogAndroidHelpers.DictionaryToJavaMap(attributes);

            // Because they're nullable, statusCode and size need to be converted to objects
            var javaStatusCode = statusCode != null ? new AndroidJavaObject("java.lang.Integer", (int)statusCode) : null;
            var javaSize = size != null ? new AndroidJavaObject("java.lang.Long", (long)size) : null;
            _rum.Call("stopResource", key, javaStatusCode, javaSize, javaResourceType, javaAttributes);
        }

        public void StopResourceWithError(string key, string errorType, string errorMessage, Dictionary<string, object> attributes = null)
        {
            var error = new ErrorInfo(errorType, errorMessage, null);
            StopResourceWithError(key, error, attributes);
        }

        public void StopResourceWithError(string key, ErrorInfo error, Dictionary<string, object> attributes = null)
        {
            var javaAttributes = DatadogAndroidHelpers.DictionaryToJavaMap(attributes);
            var errorSource = GetErrorSource(RumErrorSource.Network);

            _rum.Call("stopResourceWithError", key, null, error.Message, errorSource,
                error.StackTrace ?? string.Empty, error.Type, javaAttributes);
        }

        public void AddAttribute(string key, object value)
        {
            AndroidJavaObject javaValue = value == null ? null : DatadogAndroidHelpers.ObjectToJavaObject(value);
            _rum.Call("addAttribute", key, javaValue);
        }

        public void RemoveAttribute(string key)
        {
            _rum.Call("removeAttribute", key);
        }

        public void AddFeatureFlagEvaluation(string key, object value)
        {
            var javaValue = DatadogAndroidHelpers.ObjectToJavaObject(value);
            _rum.Call("addFeatureFlagEvaluation", key, javaValue);
        }

        public void StopSession()
        {
            _rum.Call("stopSession");
        }

        public void UpdateExternalRefreshRate(double frameTimeSeconds)
        {
            // The androidx JankStats API does not work for Unity apps, so as a workaround we periodically push frame
            // time samples from the Unity game thread into dd-sdk-android via this internal API call
            _rum.Call("updateExternalRefreshRate", frameTimeSeconds);
        }

        internal static AndroidJavaObject GetUserActionType(RumUserActionType action)
        {
            string actionName = action switch
            {
                RumUserActionType.Tap => "TAP",
                RumUserActionType.Scroll => "SCROLL",
                RumUserActionType.Swipe => "SWIPE",
                RumUserActionType.Custom => "CUSTOM",
                RumUserActionType.Click => "CLICK",
                _ => "CUSTOM"
            };
            using var actionTypeClass = new AndroidJavaClass("com.datadog.android.rum.RumActionType");
            return actionTypeClass.GetStatic<AndroidJavaObject>(actionName);
        }

        internal static AndroidJavaObject GetErrorSource(RumErrorSource errorSource)
        {
            string errorSourceName = errorSource switch
            {
                RumErrorSource.Source => "SOURCE",
                RumErrorSource.Network => "NETWORK",
                RumErrorSource.WebView => "WEBVIEW",
                RumErrorSource.Console => "CONSOLE",
                RumErrorSource.Custom => "CUSTOM",
                _ => "SOURCE"
            };
            using var errorSourceClass = new AndroidJavaClass("com.datadog.android.rum.RumErrorSource");
            return errorSourceClass.GetStatic<AndroidJavaObject>(errorSourceName);
        }

        internal static AndroidJavaObject GetHttpMethod(RumHttpMethod httpMethod)
        {
            string httpMethodName = httpMethod switch
            {
                RumHttpMethod.Post => "POST",
                RumHttpMethod.Get => "GET",
                RumHttpMethod.Head => "HEAD",
                RumHttpMethod.Put => "PUT",
                RumHttpMethod.Delete => "DELETE",
                RumHttpMethod.Patch => "PATCH",
                RumHttpMethod.Connect => "CONNECT",
                RumHttpMethod.Options => "OPTIONS",
                RumHttpMethod.Trace => "TRACE",
                _ => "GET"
            };
            using var resourceMethodClass = new AndroidJavaClass("com.datadog.android.rum.RumResourceMethod");
            return resourceMethodClass.GetStatic<AndroidJavaObject>(httpMethodName);
        }

        internal static AndroidJavaObject GetResourceType(RumResourceType resourceType)
        {
            string resourceTypeName = resourceType switch
            {
                RumResourceType.Document => "DOCUMENT",
                RumResourceType.Image => "IMAGE",
                RumResourceType.Xhr => "XHR",
                RumResourceType.Beacon => "BEACON",
                RumResourceType.Css => "CSS",
                RumResourceType.Fetch => "FETCH",
                RumResourceType.Font => "FONT",
                RumResourceType.Js => "JS",
                RumResourceType.Media => "MEDIA",
                RumResourceType.Other => "OTHER",
                RumResourceType.Native => "NATIVE",
                _ => "OTHER"
            };
            using var rumResourceKindClass = new AndroidJavaClass("com.datadog.android.rum.RumResourceKind");
            return rumResourceKindClass.GetStatic<AndroidJavaObject>(resourceTypeName);
        }
    }
}
