// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

import Foundation
import DatadogCore
import DatadogLogs
@_spi(Experimental) import DatadogRUM
import DatadogCrashReporting
import DatadogInternal

private enum UnityConfigurationError: Error, CustomStringConvertible {
    case invalidEnum(field: String, value: Int)
    case invalidString(field: String)

    var description: String {
        switch self {
        case let .invalidEnum(field, value): return "Invalid \(field) value: \(value)."
        case let .invalidString(field): return "Missing or invalid \(field); expected a non-empty UTF-8 string."
        }
    }
}

private func requiredString(_ pointer: CString, field: String) throws -> String {
    guard let value = String(cString: pointer, encoding: .utf8), !value.isEmpty else {
        throw UnityConfigurationError.invalidString(field: field)
    }
    return value
}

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
    let NonFatalAppHangThreshold: Double?
    let EnableTimeseries: Bool
    let TimeseriesTypes: Int
    let TrackResourceHeaders: String?

    func sdkVerbosity() throws -> CoreLoggerLevel {
        switch SdkVerbosity {
        case 0: return .debug
        case 1: return .warn
        case 2: return .error
        case 3: return .critical
        default: throw UnityConfigurationError.invalidEnum(field: "SdkVerbosity", value: SdkVerbosity)
        }
    }

    func site() throws -> DatadogSite {
        switch Site {
        case 0: return .us1
        case 1: return .us3
        case 2: return .us5
        case 3: return .eu1
        case 4: return .us1_fed
        case 5: return .ap1
        case 6: return .ap2
        default: throw UnityConfigurationError.invalidEnum(field: "Site", value: Site)
        }
    }

    func batchSize() throws -> Datadog.Configuration.BatchSize {
        switch BatchSize {
        case 0: return .small
        case 1: return .medium
        case 2: return .large
        default: throw UnityConfigurationError.invalidEnum(field: "BatchSize", value: BatchSize)
        }
    }

    func uploadFrequency() throws -> Datadog.Configuration.UploadFrequency {
        switch UploadFrequency {
        case 0: return .frequent
        case 1: return .average
        case 2: return .rare
        default: throw UnityConfigurationError.invalidEnum(field: "UploadFrequency", value: UploadFrequency)
        }
    }

    func batchProcessingLevel() throws -> Datadog.Configuration.BatchProcessingLevel {
        switch BatchProcessingLevel {
        case 0: return .low
        case 1: return .medium
        case 2: return .high
        default: throw UnityConfigurationError.invalidEnum(field: "BatchProcessingLevel", value: BatchProcessingLevel)
        }
    }

    func vitalsUpdateFrequency() throws -> RUM.Configuration.VitalsFrequency? {
        switch VitalsUpdateFrequency {
        case 0: return nil
        case 1: return .frequent
        case 2: return .average
        case 3: return .rare
        default: throw UnityConfigurationError.invalidEnum(field: "VitalsUpdateFrequency", value: VitalsUpdateFrequency)
        }
    }

    func timeseriesTypes() throws -> Set<RUM.Configuration.TimeseriesType> {
        guard TimeseriesTypes & ~3 == 0 else {
            throw UnityConfigurationError.invalidEnum(field: "TimeseriesTypes", value: TimeseriesTypes)
        }
        var types: Set<RUM.Configuration.TimeseriesType> = []
        if TimeseriesTypes & 1 != 0 { types.insert(.memory) }
        if TimeseriesTypes & 2 != 0 { types.insert(.cpu) }
        return types
    }
}

@_cdecl("Datadog_Initialize")
func Datadog_Initialize(optionsJSON: CString, buildID: CString, sdkVersion: CString,
                        unityVersion: CString, includeTestAssemblies: Int32,
                        errorBuffer: CString, errorCapacity: Int32,
                        errorLength: UnsafeMutablePointer<Int32>) -> Int32 {
    errorLength.pointee = 0
    guard errorCapacity > 0 else { return 0 }
    do {
        let json = try requiredString(optionsJSON, field: "optionsJSON")
        let buildID = try requiredString(buildID, field: "buildID")
        let sdkVersion = try requiredString(sdkVersion, field: "sdkVersion")
        let unityVersion = try requiredString(unityVersion, field: "unityVersion")
        let options = try JSONDecoder().decode(UnityConfiguration.self, from: Data(json.utf8))
        let verbosity = try options.sdkVerbosity()
        let service = options.ServiceName.flatMap { $0.isEmpty ? nil : $0 }
        var config = Datadog.Configuration(
            clientToken: options.ClientToken,
            env: options.Env,
            site: try options.site(),
            service: service,
            batchSize: try options.batchSize(),
            uploadFrequency: try options.uploadFrequency(),
            batchProcessingLevel: try options.batchProcessingLevel()
        )
        config._internal_mutation {
            $0.additionalConfiguration = [
                "_dd.source": "unity",
                "_dd.native_source_type": "ios+il2cpp",
                "_dd.build_id": buildID,
                "_dd.sdk_version": sdkVersion
            ]
        }
        var rumConfiguration: RUM.Configuration?
        if options.RumEnabled {
            var rumConfig = RUM.Configuration(applicationID: options.RumApplicationId)
            if !options.CustomEndpoint.isEmpty {
                rumConfig.customEndpoint = URL(string: "\(options.CustomEndpoint)/api/v2/rum")
            }
            rumConfig.vitalsUpdateFrequency = try options.vitalsUpdateFrequency()
            rumConfig.sessionSampleRate = options.SessionSampleRate
            rumConfig.telemetrySampleRate = options.TelemetrySampleRate
            rumConfig.appHangThreshold = options.NonFatalAppHangThreshold
            if options.EnableTimeseries {
                rumConfig.timeseries = RUM.Configuration.Timeseries(collectTypes: try options.timeseriesTypes())
            }
            if includeTestAssemblies != 0 {
                rumConfig._internal_mutation { $0.configurationTelemetrySampleRate = 100 }
            }
            rumConfiguration = rumConfig
        }

        Datadog.verbosityLevel = verbosity
        Datadog.initialize(with: config, trackingConsent: .pending)

        var logsConfig = Logs.Configuration()
        if !options.CustomEndpoint.isEmpty {
            logsConfig.customEndpoint = URL(string: "\(options.CustomEndpoint)/api/v2/logs")
        }
        Logs.enable(with: logsConfig)

        if let rumConfiguration = rumConfiguration {
            DatadogUnityRumContextFeature.register()
            RUM.enable(with: rumConfiguration)
        }

        if options.CrashReportingEnabled {
            CrashReporting.enable()
        }
        CoreRegistry.default.telemetry.configuration(
            trackResourceHeaders: options.TrackResourceHeaders,
            unityVersion: unityVersion
        )
        return 1
    } catch {
        let message = "Datadog SDK initialization failed: \(error)"
        let bytes = Array(message.utf8.prefix(Int(errorCapacity) - 1))
        for (index, byte) in bytes.enumerated() {
            errorBuffer[index] = CChar(bitPattern: byte)
        }
        errorBuffer[bytes.count] = 0
        errorLength.pointee = Int32(bytes.count)
        return 0
    }
}
