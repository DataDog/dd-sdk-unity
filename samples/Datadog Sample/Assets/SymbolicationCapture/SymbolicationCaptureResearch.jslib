// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

// Capture-only, read-only readiness probe. This does not alter SDK behavior.
mergeInto(LibraryManager.library, {
    SymbolicationCapture_RumReady: function() {
        try {
            return typeof DD_RUM !== 'undefined' &&
                typeof DD_RUM.getInternalContext === 'function' &&
                !!DD_RUM.getInternalContext() ? 1 : 0;
        } catch (error) {
            return 0;
        }
    }
});
