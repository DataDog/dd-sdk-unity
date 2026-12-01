// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

import Foundation
import DatadogCore
import DatadogLogs
@_spi(Experimental) import DatadogRUM
import DatadogCrashReporting
import DatadogInternal

// Field names match the C# runtime configuration payload.
private struct UnityConfiguration: Decodable {
    let ClientToken: String
    let Env: String
    let ServiceName: String?
    let Site: Int
    let SdkVerbosity: Int
    let CustomEndpoint: String
    let BatchSize: Int
    let UploadFrequency: Int
    let BatchProcessingLevel: Int
    let CrashReportingEnabled: Bool
    let RumEnabled: Bool
    let RumApplicationId: String
    let VitalsUpdateFrequency: Int
    let SessionSampleRate: Float
    let TelemetrySampleRate: Float
    let TrackNonFatalAppHangs: Bool
    let NonFatalAppHangThreshold: Double
    let EnableTimeseries: Bool
    let TimeseriesTypes: Int

    var site: DatadogSite {
        switch Site {
        case 0: return .us1
        case 1: return .us3
        case 2: return .us5
        case 3: return .eu1
        case 4: return .us1_fed
        case 5: return .ap1
        case 6: return .ap2
        default: return .us1
        }
    }

    var batchSize: Datadog.Configuration.BatchSize {
        switch BatchSize {
        case 0: return .small
        case 2: return .large
        default: return .medium
        }
    }

    var uploadFrequency: Datadog.Configuration.UploadFrequency {
        switch UploadFrequency {
        case 0: return .frequent
        case 2: return .rare
        default: return .average
        }
    }

    var batchProcessingLevel: Datadog.Configuration.BatchProcessingLevel {
        switch BatchProcessingLevel {
        case 0: return .low
        case 2: return .high
        default: return .medium
        }
    }
}

@_cdecl("Datadog_Initialize")
func Datadog_Initialize(optionsJSON: CString?, buildID: CString?, sdkVersion: CString?,
                        unityVersion: CString?, includeTestAssemblies: Int32) {
    guard let json = decodeCString(cString: optionsJSON), let data = json.data(using: .utf8) else {
        return
    }

    do {
        let options = try JSONDecoder().decode(UnityConfiguration.self, from: data)
        Datadog.verbosityLevel = CoreLoggerLevel(rawValue: options.SdkVerbosity)
        let service = options.ServiceName.flatMap { $0.isEmpty ? nil : $0 }
        var config = Datadog.Configuration(
            clientToken: options.ClientToken,
            env: options.Env,
            site: options.site,
            service: service,
            batchSize: options.batchSize,
            uploadFrequency: options.uploadFrequency,
            batchProcessingLevel: options.batchProcessingLevel
        )
        config._internal_mutation {
            $0.additionalConfiguration = [
                "_dd.source": "unity",
                "_dd.native_source_type": "ios+il2cpp",
                "_dd.build_id": decodeCString(cString: buildID) ?? "",
                "_dd.sdk_version": decodeCString(cString: sdkVersion) ?? ""
            ]
        }
        Datadog.initialize(with: config, trackingConsent: .pending)

        var logsConfig = Logs.Configuration()
        if !options.CustomEndpoint.isEmpty {
            logsConfig.customEndpoint = URL(string: "\(options.CustomEndpoint)/api/v2/logs")
        }
        Logs.enable(with: logsConfig)

        if options.RumEnabled {
            DatadogUnityRumContextFeature.register()
            var rumConfig = RUM.Configuration(applicationID: options.RumApplicationId)
            if !options.CustomEndpoint.isEmpty {
                rumConfig.customEndpoint = URL(string: "\(options.CustomEndpoint)/api/v2/rum")
            }
            switch options.VitalsUpdateFrequency {
            case 1: rumConfig.vitalsUpdateFrequency = .frequent
            case 2: rumConfig.vitalsUpdateFrequency = .average
            case 3: rumConfig.vitalsUpdateFrequency = .rare
            default: rumConfig.vitalsUpdateFrequency = nil
            }
            rumConfig.sessionSampleRate = options.SessionSampleRate
            rumConfig.telemetrySampleRate = options.TelemetrySampleRate
            rumConfig.appHangThreshold = options.TrackNonFatalAppHangs ? options.NonFatalAppHangThreshold : nil
            if options.EnableTimeseries {
                var types: Set<RUM.Configuration.TimeseriesType> = []
                if options.TimeseriesTypes & 1 != 0 { types.insert(.memory) }
                if options.TimeseriesTypes & 2 != 0 { types.insert(.cpu) }
                rumConfig.timeseries = RUM.Configuration.Timeseries(collectTypes: types)
            }
            if includeTestAssemblies != 0 {
                rumConfig._internal_mutation { $0.configurationTelemetrySampleRate = 100 }
            }
            RUM.enable(with: rumConfig)
        }

        if options.CrashReportingEnabled {
            CrashReporting.enable()
        }
        if let version = decodeCString(cString: unityVersion) {
            CoreRegistry.default.telemetry.configuration(unityVersion: version)
        }
    } catch {
        NSLog("Datadog SDK initialization failed: %@", String(describing: error))
        return
    }
}
