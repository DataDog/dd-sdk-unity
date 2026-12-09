// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

mergeInto(LibraryManager.library, {
    DDTests_SetResult: function(result) {
        window.__datadogIntegrationTestResult = UTF8ToString(result);
    },

    DDTests_SetRumBridgeFailure: function(enabled) {
        if (enabled) {
            this._datadogTestStartView = DD_RUM.startView;
            DD_RUM.startView = function() {
                throw new Error('Test RUM bridge failure');
            };
        } else {
            DD_RUM.startView = this._datadogTestStartView;
            delete this._datadogTestStartView;
        }
    },

    DDTests_SetLogsBridgeFailure: function(enabled) {
        if (enabled) {
            this._datadogTestLoggers = this._activeLoggers;
            this._activeLoggers = undefined;
        } else {
            this._activeLoggers = this._datadogTestLoggers;
            delete this._datadogTestLoggers;
        }
    },

    DDTests_CountLoggers: function(name) {
        const loggerName = UTF8ToString(name);
        return Object.values(this._activeLoggers).filter(function(logger) {
            const context = logger.getContext();
            return context.logger && context.logger.name === loggerName;
        }).length;
    }
});
