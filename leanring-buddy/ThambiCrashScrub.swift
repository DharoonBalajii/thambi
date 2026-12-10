//
//  ThambiCrashScrub.swift
//  leanring-buddy
//
//  What a crash report may carry (CrashReportRules.cs on Windows). Pure rules, no Sentry, so the
//  core tests cover them. Reports hold the error's kind, where in Thambi's code it happened, and
//  the app and macOS versions: never the user, the Mac's name, an IP address, breadcrumbs, or
//  text that could come from the screen, a question or an answer.
//

import Foundation

nonisolated enum ThambiCrashScrub {
    /// A Sentry DSN: https://<public key>@<host>/<project id>. Nothing else is used.
    static func isPlausibleDSN(_ dsn: String?) -> Bool {
        guard let dsn, dsn.count <= 300 else { return false }
        return dsn.range(of: #"^https://[0-9a-f]{16,64}@[A-Za-z0-9.-]+/[0-9]+$"#, options: .regularExpression) != nil
    }

    private static let replacements: [(pattern: String, with: String)] = [
        (#"(?i)([A-Za-z]:)?\\Users\\[^\\/:*?"<>|\r\n]+"#, #"$1\\Users\\~"#),
        (#"/(Users|home|Volumes)/[^/]+"#, "/$1/~"),
        (#"\\\\[^\\/]+\\[^\\/]+"#, #"\\\\~\\~"#),
        (#"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}"#, "<email>"),
        (#"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}(\.[A-Za-z0-9_-]*)?"#, "<token>"),
        (#"thb_[A-Za-z0-9_-]{8,}"#, "thb_<token>"),
        (#"\b(sk|pk|rk)[-_][A-Za-z0-9_-]{8,}"#, "<key>"),
        (#"(?i)\bINV-[A-Z0-9]{4}-[A-Z0-9]{4}-[A-Z0-9]{4}\b"#, "<invite>"),
    ]

    /// Removes user names in paths, email addresses, tokens, keys and invite codes, and caps the length.
    static func scrub(_ text: String?, maxLength: Int = 300) -> String {
        guard var result = text, !result.isEmpty else { return "" }
        for (pattern, replacement) in replacements {
            result = result.replacingOccurrences(of: pattern, with: replacement, options: .regularExpression)
        }
        return result.count > maxLength ? String(result.prefix(maxLength)) : result
    }

    /// The crash's own words are kept only when they are exactly what the system writes for a
    /// signal, a Mach exception or a hang ("EXC_BAD_ACCESS > KERN_INVALID_ADDRESS at 0x10",
    /// "Signal 6, Code 0", "App hanging for at least 2000 ms."). Anything else (a Swift message,
    /// an exception reason, extra text after those words) could hold text from the screen or an
    /// answer, so it is dropped.
    static func keptExceptionValue(_ value: String?, mechanism: String?) -> String? {
        guard let value, let mechanism, ["mach", "signal", "AppHang"].contains(mechanism) else { return nil }
        let systemWords = #"^((Exception \d+, Code \d+(, Subcode \d+)?|Signal \d+, Code \d+|EXC_[A-Z_]+|SIG[A-Z]+)( > [A-Z_]+( at 0x[0-9a-fA-F]+)?)?|App [Hh]anging for (at least )?\d+ ms\.?)$"#
        return value.range(of: systemWords, options: .regularExpression) != nil ? value : nil
    }
}
