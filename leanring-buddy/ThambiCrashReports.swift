//
//  ThambiCrashReports.swift
//  leanring-buddy
//
//  Crash reports to Sentry (CrashReports.cs on Windows). On unless the student turns off "Send
//  crash reports" in the menu bar panel, and only in builds with Sentry in Vendor/sentry
//  (scripts/fetch-sentry.sh) and a Sentry address: the
//  "Add crash report address" build phase reads it from the git-ignored sentry.env into Info.plist.
//  Debug builds report only with THAMBI_SENTRY_IN_DEBUG=1, so development crashes stay here.
//
//  A report holds the error's kind, where in Thambi's code it happened, and the app and macOS
//  versions. ThambiCrashScrub strips the rest before anything leaves the Mac. No breadcrumbs, no
//  sessions, no performance tracing, no screenshots.
//

import Foundation
#if canImport(Sentry)
import Sentry
#endif

nonisolated enum ThambiCrashReports {
    /// The switch in the panel and on "What leaves this Mac". On until the student turns it off.
    static var isEnabled: Bool {
        get { NetworkSettings.crashReportsEnabled }
        set {
            UserDefaults.standard.set(newValue, forKey: NetworkSettings.crashReportsKey)
            if newValue { start() } else { stop() }
        }
    }

    /// The Sentry address built into this copy of Thambi, or nil (no reports).
    static var dsn: String? {
        #if DEBUG
        guard ProcessInfo.processInfo.environment["THAMBI_SENTRY_IN_DEBUG"] == "1" else { return nil }
        #endif
        let value = Bundle.main.object(forInfoDictionaryKey: "ThambiSentryDSN") as? String
        return ThambiCrashScrub.isPlausibleDSN(value) ? value : nil
    }

    /// Where Sentry keeps crash files until they are sent: inside Thambi's own cache folder, so
    /// turning reports off and "Erase everything" both remove them.
    static var cacheFolder: URL {
        FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("com.dharoon.thambi/sentry", isDirectory: true)
    }

    static func start() {
        #if canImport(Sentry)
        // Sentry makes its own connections, not the network door, so ask the door here.
        let isOpen = NetworkGate.app.isOpen(.crashReports)
        // Nothing is sent before the policy that describes crash reports (version 9) is agreed to.
        guard isOpen, ThambiPrivacy.hasAcceptedCurrentVersion, let dsn else {
            if !isOpen { forgetSavedReports() }
            return
        }
        guard !SentrySDK.isEnabled else { return }
        let version = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "unknown"
        let build = Bundle.main.infoDictionary?["CFBundleVersion"] as? String ?? "0"
        SentrySDK.start { options in
            options.dsn = dsn
            options.cacheDirectoryPath = cacheFolder.path
            options.releaseName = "thambi-mac@\(version)+\(build)"
            options.environment = "production"
            options.debug = false
            options.sendDefaultPii = false
            options.maxBreadcrumbs = 0
            options.enableAutoBreadcrumbTracking = false
            options.enableNetworkBreadcrumbs = false
            options.enableNetworkTracking = false
            options.enableCaptureFailedRequests = false
            options.enableAutoSessionTracking = false
            options.enableAutoPerformanceTracing = false
            options.tracesSampleRate = 0
            options.sendClientReports = false
            options.enableCrashHandler = true
            options.enableAppHangTracking = true
            options.enableUncaughtNSExceptionReporting = true   // the reason is dropped below
            options.enableMetricKit = false
            options.enableMetricKitRawPayload = false
            options.enableWatchdogTerminationTracking = false
            options.enablePersistingTracesWhenCrashing = false
            options.enableSwizzling = false
            options.enableFileManagerSwizzling = false
            options.enableLogs = false
            options.beforeBreadcrumb = { _ in nil }
            options.beforeSend = { event in
                // "Last used" is when a report goes, not when Sentry started waiting for one.
                NetworkUseLog.mark(.crashReports)
                return scrubbed(event)
            }
        }
        #endif
    }

    static func stop() {
        #if canImport(Sentry)
        if SentrySDK.isEnabled { SentrySDK.close() }
        #endif
        forgetSavedReports()
    }

    /// A report saved while the switch was on is never sent after it is turned off.
    static func forgetSavedReports() {
        try? FileManager.default.removeItem(at: cacheFolder)
    }

    #if canImport(Sentry)
    /// The context fields a report may keep; everything else in a context is dropped.
    private static let keptContext: [String: Set<String>] = [
        "device": ["family", "model", "arch", "memory_size", "free_memory", "usable_memory", "storage_size", "free_storage", "processor_count", "simulator", "type"],
        "os": ["name", "version", "build", "kernel_version", "rooted", "type"],
        "app": ["app_version", "app_build", "build_type", "app_start_time", "in_foreground", "type"],
        "culture": ["locale", "timezone", "calendar", "is_24_hour_format", "type"],
    ]

    /// Everything but the error's shape is removed here, on the Mac.
    private static func scrubbed(_ event: Event) -> Event? {
        event.user = nil
        event.request = nil
        event.serverName = nil
        event.breadcrumbs = nil
        event.message = nil
        event.tags = nil
        event.extra = nil
        event.dist = nil
        var context: [String: [String: Any]] = [:]
        for (name, fields) in event.context ?? [:] {
            guard let kept = keptContext[name] else { continue }
            context[name] = fields.filter { kept.contains($0.key) }
        }
        event.context = context
        for exception in event.exceptions ?? [] {
            exception.value = ThambiCrashScrub.keptExceptionValue(exception.value, mechanism: exception.mechanism?.type) ?? ""
            exception.mechanism?.desc = nil
            exception.mechanism?.data = nil
            exception.mechanism?.helpLink = nil
            exception.mechanism?.meta = nil
            scrubFrames(exception.stacktrace?.frames)
        }
        for thread in event.threads ?? [] {
            thread.name = nil
            scrubFrames(thread.stacktrace?.frames)
        }
        for image in event.debugMeta ?? [] {
            if let file = image.codeFile { image.codeFile = ThambiCrashScrub.scrub(file) }
        }
        return event
    }

    private static func scrubFrames(_ frames: [Frame]?) {
        for frame in frames ?? [] {
            if let package = frame.package { frame.package = ThambiCrashScrub.scrub(package) }
            if let fileName = frame.fileName { frame.fileName = ThambiCrashScrub.scrub(fileName) }
        }
    }
    #endif
}
