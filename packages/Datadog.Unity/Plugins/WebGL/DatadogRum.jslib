// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2025-Present Datadog, Inc.
"use strict";

let ddRumLib = {
    DDRum_IsAvailable: function() {
        return ddUnitySafeCall('DDRum_IsAvailable', () => {
            return typeof DD_RUM !== 'undefined' && !!DD_RUM;
        }, false);
    },

    DDRum_SetUserInfo: function(userInfo) {
        return ddUnitySafeCall('DDRum_SetUserInfo', () => {
            let jsUserInfo = JSON.parse(UTF8ToString(userInfo));
            DD_RUM.setUser(jsUserInfo);
        });
    },

    DDRum_ClearUserInfo: function() {
        return ddUnitySafeCall('DDRum_ClearUserInfo', () => {
            DD_RUM.clearUser();
        });
    },

    DDRum_SetTrackingConsent: function(rawTrackingConsent) {
        return ddUnitySafeCall('DDRum_SetTrackingConsent', () => {
            DD_RUM.setTrackingConsent(UTF8ToString(rawTrackingConsent));
        });
    },

    DDRum_SetUserProperties: function(properties) {
        return ddUnitySafeCall('DDRum_SetUserProperties', () => {
            let jsProperties = JSON.parse(UTF8ToString(properties)) || {};
            for (var key in jsProperties) {
                DD_RUM.setUserProperty(key, jsProperties[key]);
            }
        });
    },

    DDRum_InitRum: function(rawConfiguration) {
        return ddUnitySafeCall('DDRum_InitRum', () => {
            let self = this;
            this._rumPlugin = {
                name: 'DatadogUnityWeb',
                onRumStart: function(options) {
                    self.addEvent = options.addEvent;
                }
            };

            // Use the same clock sources as Browser SDK view tracking.
            this.getEventClocks = () => ({
                relative: performance.now(),
                timeStamp: new Date().getTime(),
            });

            let configStr = UTF8ToString(rawConfiguration);
            let config = JSON.parse(configStr);
            // Replace regex strings in allowedTracingUrls with actual JS RegExp
            config.allowedTracingUrls = config.allowedTracingUrls.map((val) => {
                return {
                    match: RegExp(val.match),
                    propagatorTypes: val.propagatorTypes
                };
            });
            config.plugins = [this._rumPlugin];

            DD_RUM.init(config);
        });
    },

    DDRum_AddAttribute: function(rawAttributes) {
        return ddUnitySafeCall('DDRum_AddAttribute', () => {
            let attributeStr = UTF8ToString(rawAttributes);
            let attribute = JSON.parse(attributeStr);
            DD_RUM.setGlobalContextProperty(attribute.key, attribute.value);
        });
    },

    DDRum_RemoveAttribute: function(rawKey) {
        return ddUnitySafeCall('DDRum_RemoveAttribute', () => {
            let key = UTF8ToString(rawKey);
            DD_RUM.removeGlobalContextProperty(key);
        });
    },

    DDRum_AddError: function(rawErrorKind, rawErrorMessage, rawErrorStackTrace, rawErrorSource, rawAttributes) {
        return ddUnitySafeCall('DDRum_AddError', () => {
            let id = crypto.randomUUID();
            let attributesStr = UTF8ToString(rawAttributes);
            let attributes = JSON.parse(attributesStr) || {};

            let clocks = this.getEventClocks();

            let source = UTF8ToString(rawErrorSource);
            let message = UTF8ToString(rawErrorMessage);
            let errorType = UTF8ToString(rawErrorKind);
            let stack = null;
            if (rawErrorStackTrace) {
                stack = UTF8ToString(rawErrorStackTrace);
            }

            let fingerprint = attributes['_dd.error.fingerprint'];

            this.addEvent(
                clocks.relative,
                {
                    date: clocks.timeStamp,
                    type: 'error',
                    context: attributes,
                    error: {
                        id,
                        message,
                        source,
                        stack,
                        type: errorType,
                        fingerprint
                    },
                },
                {}
            );
        });
    },

    DDRum_AddResourceError: function(rawMethod, rawUrl, rawErrorKind, rawErrorMessage, rawErrorStackTrace, rawAttributes) {
        return ddUnitySafeCall('DDRum_AddResourceError', () => {
            let id = crypto.randomUUID();
            let attributesStr = UTF8ToString(rawAttributes);
            let attributes = JSON.parse(attributesStr) || {};

            let clocks = this.getEventClocks();

            let method = UTF8ToString(rawMethod);
            let url = UTF8ToString(rawUrl);
            let message = UTF8ToString(rawErrorMessage);
            let errorType = UTF8ToString(rawErrorKind);
            let stack = null;
            if (rawErrorStackTrace) {
                stack = UTF8ToString(rawErrorStackTrace);
            }

            let fingerprint = attributes['_dd.error.fingerprint'];

            this.addEvent(
                clocks.relative,
                {
                    date: clocks.timeStamp,
                    type: 'error',
                    context: attributes,
                    error: {
                        id,
                        message,
                        source: 'network',
                        stack,
                        type: errorType,
                        fingerprint,
                        resource: {
                            method,
                            url,
                            status_code: 0,
                        },
                    },
                },
                {},
            );
        });
    },

    DDRum_AddTiming: function(rawName) {
        return ddUnitySafeCall('DDRum_AddTiming', () => {
            let name = UTF8ToString(rawName);
            DD_RUM.addTiming(name);
        });
    },

    DDRum_AddAction: function(rawType, rawName, rawAttributes) {
        return ddUnitySafeCall('DDRum_AddAction', () => {
            let id = crypto.randomUUID();
            let name = UTF8ToString(rawName);
            let type = UTF8ToString(rawType);
            let attributesStr = UTF8ToString(rawAttributes);

            let attributes = JSON.parse(attributesStr);

            let clocks = this.getEventClocks();

            this.addEvent(
                clocks.relative,
                {
                    type: 'action',
                    date: clocks.timeStamp,
                    context: attributes,
                    action: {
                        id,
                        type,
                        target: {
                            name
                        }
                    }
                },
                {},
            );
        });
    },

    DDRum_StartAction: function(rawType, rawName, rawAttributes) {
        return ddUnitySafeCall('DDRum_StartAction', () => {
            let name = UTF8ToString(rawName);
            let type = UTF8ToString(rawType);
            let attributesStr = UTF8ToString(rawAttributes);

            let attributes = JSON.parse(attributesStr);

            DD_RUM.startAction(
                name,
                {
                    context: attributes,
                    type: type,
                }
            );
        });
    },

    DDRum_StopAction: function(rawType, rawName, rawAttributes) {
        return ddUnitySafeCall('DDRum_StopAction', () => {
            let name = UTF8ToString(rawName);
            let type = UTF8ToString(rawType);
            let attributesStr = UTF8ToString(rawAttributes);

            let attributes = JSON.parse(attributesStr);

            DD_RUM.stopAction(
                name,
                {
                    context: attributes,
                    type: type,
                }
            );
        });
    },

    DDRum_StartResource: function(rawKey, rawHttpMethod, rawUrl, rawAttributes) {
        return ddUnitySafeCall('DDRum_StartResource', () => {
            let key = UTF8ToString(rawKey);
            let httpMethod = UTF8ToString(rawHttpMethod);
            let url = UTF8ToString(rawUrl);
            let attributesStr = UTF8ToString(rawAttributes);
            let attributes = JSON.parse(attributesStr) || {};

            DD_RUM.startResource(
                url,
                {
                    type: 'other',
                    method: httpMethod,
                    resourceKey: key,
                    context: attributes,
                }
            )
        });
    },

    DDRum_StopResource: function(rawUrl, rawOptions) {
        return ddUnitySafeCall('DDRum_StopResource', () => {
            let url = UTF8ToString(rawUrl);
            let options = JSON.parse(UTF8ToString(rawOptions));

            DD_RUM.stopResource(url, options);
        });
    },

    DDRum_AddFeatureFlagEvaluation: function(rawAttribute) {
        return ddUnitySafeCall('DDRum_AddFeatureFlagEvaluation', () => {
            let attributeStr = UTF8ToString(rawAttribute);
            let attribute = JSON.parse(attributeStr);
            DD_RUM.addFeatureFlagEvaluation(attribute.name, attribute.value);
        });
    },

    DDRum_StartView: function(rawViewName, rawAttributes) {
        return ddUnitySafeCall('DDRum_StartView', () => {
            let viewName = UTF8ToString(rawViewName);
            let attributesStr = UTF8ToString(rawAttributes);
            let jsAttributes = JSON.parse(attributesStr) || {};

            DD_RUM.startView({
                name: viewName,
                context: jsAttributes,
            });
        });
    },

    DDRum_StopSession: function() {
        return ddUnitySafeCall('DDRum_StopSession', () => {
            DD_RUM.stopSession();
        });
    }
};

autoAddDeps(ddRumLib, '$ddUnitySafeCall');
mergeInto(LibraryManager.library, ddRumLib);
