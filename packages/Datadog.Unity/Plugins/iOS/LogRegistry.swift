// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

import Foundation

final class LogRegistry<Logger> {
    private let lock = NSLock()
    private var logs: [String: Logger] = [:]

    func register(_ logger: Logger) -> String {
        let id = UUID().uuidString
        lock.lock()
        defer { lock.unlock() }
        logs[id] = logger
        return id
    }

    func logger(for id: String) -> Logger? {
        lock.lock()
        defer { lock.unlock() }
        return logs[id]
    }

    func removeLogger(for id: String) {
        lock.lock()
        defer { lock.unlock() }
        logs.removeValue(forKey: id)
    }
}
