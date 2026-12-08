// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.
"use strict";

let ddHelpersLib = {
    $ddUnityBridge: {
        errorCallback: 0,
    },

    DDUnity_SetErrorCallback: function(callback) {
        ddUnityBridge.errorCallback = callback;
    },

    $ddUnitySafeCall: function(operation, callback, fallback) {
        try {
            return callback();
        } catch (error) {
            if (!ddUnityBridge.errorCallback) {
                return fallback;
            }

            let operationPtr = 0;
            let errorPtr = 0;
            let kindPtr = 0;
            try {
                operationPtr = stringToNewUTF8(operation);
                errorPtr = stringToNewUTF8(error && error.stack || String(error));
                kindPtr = error && typeof error.name === 'string' ? stringToNewUTF8(error.name) : 0;
                // viii is the C# callback's native method signature: void return and three 32-bit UTF-8 string pointers.
                dynCall('viii', ddUnityBridge.errorCallback, [operationPtr, errorPtr, kindPtr]);
            } catch (reportingError) {
                // Error reporting must not interrupt the player.
            } finally {
                _free(operationPtr);
                _free(errorPtr);
                _free(kindPtr);
            }
            return fallback;
        }
    }
};

autoAddDeps(ddHelpersLib, '$ddUnityBridge');
autoAddDeps(ddHelpersLib, '$stringToNewUTF8');
autoAddDeps(ddHelpersLib, '$dynCall');
// The linker uses the native C name 'free'; its JavaScript binding is _free.
autoAddDeps(ddHelpersLib, 'free');
mergeInto(LibraryManager.library, ddHelpersLib);
