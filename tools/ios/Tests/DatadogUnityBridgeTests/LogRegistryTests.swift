// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

import Dispatch
import XCTest
@testable import DatadogUnityBridge

private final class TestLogger {}

final class LogRegistryTests: XCTestCase {
    func testReturnsRegisteredLogger() {
        let registry = LogRegistry<TestLogger>()
        let first = TestLogger()
        let second = TestLogger()
        let firstID = registry.register(first)
        let secondID = registry.register(second)

        XCTAssertNotEqual(firstID, secondID)
        XCTAssertTrue(registry.logger(for: firstID) === first)
        XCTAssertTrue(registry.logger(for: secondID) === second)
    }

    func testUnknownLoggerReturnsNil() {
        XCTAssertNil(LogRegistry<TestLogger>().logger(for: "unknown"))
    }

    func testRemovalReleasesOnlyTheRemovedLogger() {
        let registry = LogRegistry<TestLogger>()
        weak var removedLogger: TestLogger?
        let removedID: String
        do {
            let logger = TestLogger()
            removedLogger = logger
            removedID = registry.register(logger)
        }
        let remaining = TestLogger()
        let remainingID = registry.register(remaining)

        XCTAssertNotNil(removedLogger)
        registry.removeLogger(for: removedID)
        registry.removeLogger(for: removedID)

        XCTAssertNil(removedLogger)
        XCTAssertNil(registry.logger(for: removedID))
        XCTAssertTrue(registry.logger(for: remainingID) === remaining)
    }

    func testConcurrentRegistrationRemovalAndLookup() {
        let registry = LogRegistry<TestLogger>()
        let original = TestLogger()
        let originalID = registry.register(original)
        let readerReady = DispatchSemaphore(value: 0)
        let start = DispatchSemaphore(value: 0)
        let reads = DispatchGroup()

        DispatchQueue.global().async(group: reads) {
            readerReady.signal()
            start.wait()
            for _ in 0..<1_000_000 {
                if registry.logger(for: originalID) !== original {
                    XCTFail("Concurrent registration changed the existing logger")
                    return
                }
            }
        }

        readerReady.wait()
        start.signal()
        for _ in 0..<30_000 {
            let logger = TestLogger()
            let id = registry.register(logger)
            XCTAssertTrue(registry.logger(for: id) === logger)
            registry.removeLogger(for: id)
        }
        XCTAssertEqual(reads.wait(timeout: .now() + 30), .success)
    }
}
