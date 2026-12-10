//
//  ThambiPhone.swift
//  leanring-buddy
//
//  Connecting the Thambi Phone app (pure rules, unit-tested in Tests/core).
//
//  The Mac asks Thambi Cloud for a single-use pairing code (POST /v1/devices/pair-code, 5 minutes)
//  and shows it as a QR code holding "thambi-pair:ABCDE-FGHJK". The phone scans it (or types it)
//  and gets its own access token, so the phone and this Mac never sign each other out. The code
//  carries no secret beyond itself: it is useless once used or after 5 minutes.
//

import Foundation

nonisolated enum ThambiPhone {

    /// What the phone looks for in the QR code (see mobile/lib/features/pairing/pair_screen.dart).
    static let qrPrefix = "thambi-pair:"

    /// Letters and digits that can't be confused (no I, O, 0, 1), as devices.js makes them.
    private static let codeCharacters = Set("ABCDEFGHJKLMNPQRSTUVWXYZ23456789")

    static func pairCodeURL(server: String) -> URL? { ThambiCloud.endpointURL(server: server, path: "/v1/devices/pair-code") }
    static func devicesURL(server: String) -> URL? { ThambiCloud.endpointURL(server: server, path: "/v1/devices") }
    static func deviceURL(server: String, id: Int) -> URL? {
        guard id > 0 else { return nil }
        return ThambiCloud.endpointURL(server: server, path: "/v1/devices/\(id)")
    }

    struct PairCode: Equatable {
        let code: String
        let expiresAt: Date
        var qrText: String { ThambiPhone.qrPrefix + code }
    }

    /// "ABCDE-FGHJK" when the text is a well-formed code, otherwise nil.
    static func normalizedCode(_ raw: String) -> String? {
        let plain = raw.uppercased().filter { !$0.isWhitespace && $0 != "-" }
        guard plain.count == 10, plain.allSatisfy(codeCharacters.contains) else { return nil }
        return "\(plain.prefix(5))-\(plain.suffix(5))"
    }

    /// The server's answer to pair-code. An answer that isn't a proper code is refused rather than shown.
    static func pairCode(from body: Data, now: Date = Date()) -> PairCode? {
        guard let json = try? JSONSerialization.jsonObject(with: body) as? [String: Any],
              let raw = json["code"] as? String, let code = normalizedCode(raw) else { return nil }
        let seconds = (json["expires_in"] as? NSNumber)?.doubleValue ?? 300
        // Never trust a lifetime longer than the server's 5 minutes, or a nonsense one.
        let lifetime = min(max(seconds, 30), 300)
        return PairCode(code: code, expiresAt: now.addingTimeInterval(lifetime))
    }

    /// "4:59", "0:07", "0:00".
    static func countdownText(until expiry: Date, now: Date = Date()) -> String {
        let left = max(0, Int(expiry.timeIntervalSince(now).rounded(.up)))
        return "\(left / 60):" + String(format: "%02d", left % 60)
    }

    struct Device: Equatable, Identifiable {
        let id: Int
        let name: String
        let platform: String
        let lastSeen: Date?
        let hasNotifications: Bool
    }

    /// GET /v1/devices -> phones on this account, oldest first. Rows that don't parse are skipped.
    static func devices(from body: Data) -> [Device]? {
        guard let json = try? JSONSerialization.jsonObject(with: body) as? [String: Any],
              let rows = json["devices"] as? [[String: Any]] else { return nil }
        return rows.compactMap { row in
            guard let id = (row["id"] as? NSNumber)?.intValue, id > 0 else { return nil }
            let name = (row["name"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            let platform = row["platform"] as? String ?? "android"
            let notifications = (row["notifications"] as? NSNumber)?.boolValue ?? false
            return Device(id: id, name: name.isEmpty ? (platform == "ios" ? "iPhone" : "Android phone") : String(name.prefix(40)),
                          platform: platform, lastSeen: (row["last_seen"] as? String).flatMap(parseDate), hasNotifications: notifications)
        }
    }

    /// Phones that weren't in `before`: the one that just scanned the code.
    static func newlyConnected(before: [Device], after: [Device]) -> [Device] {
        let known = Set(before.map(\.id))
        return after.filter { !known.contains($0.id) }
    }

    /// "Active now", "Active 5 min ago", "Active 3 h ago", "Active 2 days ago", "Not seen yet".
    static func lastSeenText(_ date: Date?, now: Date = Date()) -> String {
        guard let date else { return "Not seen yet" }
        let minutes = Int(now.timeIntervalSince(date) / 60)
        switch minutes {
        case ..<2: return "Active now"
        case ..<60: return "Active \(minutes) min ago"
        case ..<(48 * 60): return "Active \(minutes / 60) h ago"
        default: return "Active \(minutes / (24 * 60)) days ago"
        }
    }

    private static func parseDate(_ text: String) -> Date? {
        let withFraction = ISO8601DateFormatter()
        withFraction.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return withFraction.date(from: text) ?? ISO8601DateFormatter().date(from: text)
    }
}
