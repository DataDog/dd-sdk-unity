// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2025-Present Datadog, Inc.
"use strict";

let ddLogsLib = {
    DDLogs_IsAvailable: function() {
        return ddUnitySafeCall('DDLogs_IsAvailable', () => {
            return typeof DD_LOGS !== 'undefined' && !!DD_LOGS;
        }, false);
    },

    DDLogs_SetUserInfo: function(userInfo) {
        return ddUnitySafeCall('DDLogs_SetUserInfo', () => {
            let jsUserInfo = JSON.parse(UTF8ToString(userInfo));
            DD_LOGS.setUser(jsUserInfo);
        });
    },

    DDLogs_ClearUserInfo: function() {
        return ddUnitySafeCall('DDLogs_ClearUserInfo', () => {
            DD_LOGS.clearUser();
        });
    },

    DDLogs_SetTrackingConsent: function(rawTrackingConsent) {
        return ddUnitySafeCall('DDLogs_SetTrackingConsent', () => {
            DD_LOGS.setTrackingConsent(UTF8ToString(rawTrackingConsent));
        });
    },

    DDLogs_SetUserProperties: function(properties) {
        return ddUnitySafeCall('DDLogs_SetUserProperties', () => {
            let jsProperties = JSON.parse(UTF8ToString(properties)) || {};
            for (var key in jsProperties) {
                DD_LOGS.setUserProperty(key, jsProperties[key]);
            }
        });
    },

    DDLogs_InitLogs: function(jsonConfiguration) {
        return ddUnitySafeCall('DDLogs_InitLogs', () => {
            let configStr = UTF8ToString(jsonConfiguration);
            let config = JSON.parse(configStr);
            this._activeLoggers = {}
            DD_LOGS.init(config);
        });
    },

    DDLogs_CreateLogger: function(loggerId, configuration) {
        return ddUnitySafeCall('DDLogs_CreateLogger', () => {
            let loggerIdStr = UTF8ToString(loggerId);
            let configStr = UTF8ToString(configuration);
            let jsConfig = JSON.parse(configStr);

            let logger = DD_LOGS.createLogger(
                jsConfig.name,
                {}
            );
            logger.setHandler(['http', 'console']);
            this._activeLoggers[loggerIdStr] = logger;
        });
    },

    DDLogs_DestroyLogger: function(loggerId) {
        return ddUnitySafeCall('DDLogs_DestroyLogger', () => {
            if (this._activeLoggers) {
                delete this._activeLoggers[UTF8ToString(loggerId)];
            }
        });
    },

    DDLogs_AddGlobalAttributes: function(attributes) {
        return ddUnitySafeCall('DDLogs_AddGlobalAttributes', () => {
            let attributesStr = UTF8ToString(attributes);
            let jsAttributes = JSON.parse(attributesStr) || {};
            for (var key in jsAttributes) {
                DD_LOGS.setGlobalContextProperty(key, jsAttributes[key]);
            }
        });
    },

    DDLogs_RemoveGlobalAttribute: function(key) {
        return ddUnitySafeCall('DDLogs_RemoveGlobalAttribute', () => {
            let keyStr = UTF8ToString(key);
            DD_LOGS.removeGlobalContextProperty(keyStr);
        });
    },

    DDLogs_Log: function(loggerId, message, level, errorKind, errorMessage, errorStackTrace, attributes) {
        return ddUnitySafeCall('DDLogs_Log', () => {
            let loggerIdStr = UTF8ToString(loggerId);
            let logger = this._activeLoggers[loggerIdStr];
            if (!logger) {
                return;
            }

            let attributesStr = UTF8ToString(attributes);
            let jsAttributes = JSON.parse(attributesStr) || {};
            let jsError = null;
            if (errorMessage && errorKind && errorStackTrace) {
                jsError = new Error(UTF8ToString(errorMessage));
                jsError.name = UTF8ToString(errorKind);
                jsError.stack = UTF8ToString(errorStackTrace);

                let fingerprint = jsAttributes['_dd.error.fingerprint'];
                if (fingerprint) {
                    jsAttributes.remove('_dd.error.fingerprint');
                    jsAttributes['error.fingerprint'] = fingerprint;
                }
            }

            logger.log(
                UTF8ToString(message), jsAttributes, UTF8ToString(level), jsError);
        });
    },

    DDLogs_AddTag: function(loggerId, tag, value) {
        return ddUnitySafeCall('DDLogs_AddTag', () => {
            let loggerIdStr = UTF8ToString(loggerId);
            let logger = this._activeLoggers[loggerIdStr];
            if (!logger) {
                return;
            }

            let tagStr = UTF8ToString(tag);
            let valueStr = UTF8ToString(value);
            logger.addTag(tagStr, valueStr);
        });
    },

    DDLogs_RemoveTagsWithKey: function(loggerId, tag) {
        return ddUnitySafeCall('DDLogs_RemoveTagsWithKey', () => {
            let loggerIdStr = UTF8ToString(loggerId);
            let logger = this._activeLoggers[loggerIdStr];
            if (!logger) {
                return;
            }

            let tagStr = UTF8ToString(tag);
            logger.removeTagsWithKey(tagStr);
        });
    },

    DDLogs_AddAttribute: function(loggerId, jsonAttribute) {
        return ddUnitySafeCall('DDLogs_AddAttribute', () => {
            let loggerIdStr = UTF8ToString(loggerId);
            let logger = this._activeLoggers[loggerIdStr];
            if (!logger) {
                return;
            }

            let attributesStr = UTF8ToString(jsonAttribute);
            let attributes = JSON.parse(attributesStr);
            for (var key in attributes) {
                logger.setContextProperty(key, attributes[key]);
            }
        });
    },

    DDLogs_RemoveAttribute: function(loggerId, key) {
        return ddUnitySafeCall('DDLogs_RemoveAttribute', () => {
            let loggerIdStr = UTF8ToString(loggerId);
            let logger = this._activeLoggers[loggerIdStr];
            if (!logger) {
                return;
            }

            let attributeKey = UTF8ToString(key);
            logger.removeContextProperty(attributeKey);
        });
    }
};

autoAddDeps(ddLogsLib, '$ddUnitySafeCall');
mergeInto(LibraryManager.library, ddLogsLib);
