//
//  ThambiKeychain.swift
//  leanring-buddy
//
//  LOCAL ADDITION: API keys live in the macOS Keychain (encrypted, readable only by this app's
//  signature, only on this Mac, only while you are logged in) instead of a plain text file read by
//  a local proxy server. Keys are never printed or logged.
//
//  To add or change a key: put a file at ~/Library/Application Support/Thambi/thambi-keys.env with
//  lines like
//      ASSEMBLYAI_API_KEY=...
//      THAMBI_CLOUD_TOKEN=...
//  and open Thambi. It copies the keys into the Keychain and then DELETES that file, so keys never
//  stay on disk in plain text.
//

import Foundation
import Security

nonisolated enum ThambiKeychain {
    enum KeyName: String, CaseIterable {
        /// Older versions read an OpenRouter key; nothing does now. Kept so Erase removes one left behind.
        case openRouter = "OPENROUTER_API_KEY"
        case assemblyAI = "ASSEMBLYAI_API_KEY"
        /// A Notion key older versions kept. Nothing reads it now: it is removed at launch and by Erase.
        case notion = "NOTION_API_KEY"
        /// The student's personal Thambi Cloud access token (thb_...), when they use the server.
        case thambiCloud = "THAMBI_CLOUD_TOKEN"
        /// This Mac's private key for online friends chat. Made on this Mac, never sent anywhere.
        case chatIdentity = "THAMBI_CHAT_IDENTITY"
        /// The switch "Thambi can see my screen" (ScreenEyeStorage.swift). Not a key: it is kept here
        /// because an ordinary settings file is easier for something else to change.
        case savedScreenEye = "THAMBI_SCREEN_EYE"
        /// Opens the saved conversations and friends' messages on this Mac (ConversationKey.swift).
        case conversationKey = "conversation-key"
    }

    private static let serviceName = "com.dharoon.thambi.api-keys"
    static let keyImportFilePath = NSHomeDirectory() + "/Library/Application Support/Thambi/thambi-keys.env"

    /// Test runs of a Debug build (started with -ThambiDebug… arguments) never touch the Keychain:
    /// the real keys belong to the installed app, and macOS would ask for a password each time.
    static let isOffLimits: Bool = {
        #if DEBUG
        if ThambiTestRun.isActive { return true }
        return CommandLine.arguments.contains { $0.hasPrefix("-ThambiDebug") } && !CommandLine.arguments.contains("-ThambiDebugUseKeys")
        #else
        return false
        #endif
    }()

    /// What the Keychain said about one key: there, not there, or could not be asked (locked
    /// after wake, access refused). Callers that would make a new key must only do so on `missing`.
    enum Lookup: Equatable {
        case found(String)
        case missing
        case unavailable(OSStatus)
    }

    static func lookup(_ keyName: KeyName) -> Lookup {
        guard !isOffLimits else { return .missing }
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: serviceName,
            kSecAttrAccount as String: keyName.rawValue,
            kSecReturnData as String: true,
            kSecMatchLimit as String: kSecMatchLimitOne
        ]
        var result: CFTypeRef?
        let status = SecItemCopyMatching(query as CFDictionary, &result)
        if status == errSecItemNotFound { return .missing }
        guard status == errSecSuccess else { return .unavailable(status) }
        guard let data = result as? Data, let value = String(data: data, encoding: .utf8), !value.isEmpty else { return .missing }
        return .found(value)
    }

    /// Reads a key from the Keychain (nil if not stored).
    static func read(_ keyName: KeyName) -> String? {
        guard !isOffLimits else { return nil }
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: serviceName,
            kSecAttrAccount as String: keyName.rawValue,
            kSecReturnData as String: true,
            kSecMatchLimit as String: kSecMatchLimitOne
        ]
        var result: CFTypeRef?
        guard SecItemCopyMatching(query as CFDictionary, &result) == errSecSuccess,
              let data = result as? Data,
              let value = String(data: data, encoding: .utf8),
              !value.isEmpty else { return nil }
        return value
    }

    /// Stores (or replaces) a key. These items are this-device-only and never synced to iCloud.
    @discardableResult
    static func save(_ value: String, for keyName: KeyName) -> Bool {
        guard !isOffLimits else { return false }
        let identity: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: serviceName,
            kSecAttrAccount as String: keyName.rawValue
        ]
        // Update in place when it is there, so a failure never leaves no key at all.
        let changes: [String: Any] = [
            kSecValueData as String: Data(value.utf8),
            kSecAttrAccessible as String: kSecAttrAccessibleWhenUnlockedThisDeviceOnly
        ]
        let updated = SecItemUpdate(identity as CFDictionary, changes as CFDictionary)
        if updated == errSecSuccess { return true }
        guard updated == errSecItemNotFound else { return false }
        var item = identity
        item[kSecValueData as String] = Data(value.utf8)
        item[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
        item[kSecAttrSynchronizable as String] = false
        item[kSecAttrLabel as String] = "Thambi \(keyName.rawValue)"
        return SecItemAdd(item as CFDictionary, nil) == errSecSuccess
    }

    /// Adds the key of the saved conversations, and never replaces one: what the old key sealed could
    /// not be opened again. Unlike the keys above it may move to a new Mac with the Keychain.
    @discardableResult
    static func addConversationKey(_ value: String) -> Bool {
        guard !isOffLimits else { return false }
        return SecItemAdd([
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: serviceName,
            kSecAttrAccount as String: KeyName.conversationKey.rawValue,
            kSecValueData as String: Data(value.utf8),
            kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlock,
            kSecAttrSynchronizable as String: false,
            kSecAttrLabel as String: "Thambi conversation key"
        ] as [String: Any] as CFDictionary, nil) == errSecSuccess
    }

    static func delete(_ keyName: KeyName) {
        guard !isOffLimits else { return }
        SecItemDelete([kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: serviceName, kSecAttrAccount as String: keyName.rawValue] as CFDictionary)
    }

    /// Imports keys from thambi-keys.env in Thambi's data folder (if present) into the Keychain, replacing any stored
    /// value, then deletes the file. Returns how many keys were imported.
    @discardableResult
    static func importFromKeyFileIfPresent() -> Int {
        guard !isOffLimits else { return 0 }
        guard let fileContents = try? String(contentsOfFile: keyImportFilePath, encoding: .utf8) else { return 0 }

        var importedCount = 0
        for key in keysInFile(fileContents) where save(key.value, for: key.name) { importedCount += 1 }
        // Only remove the file once every key in it is safely in the Keychain.
        if importedCount > 0 {
            try? FileManager.default.removeItem(atPath: keyImportFilePath)
        }
        return importedCount
    }

    /// The keys a key file may bring. Two are no longer used, the screen switch is not a key (only the
    /// student changes that, by clicking), and the conversation key is only ever made by Thambi.
    static func keysInFile(_ fileContents: String) -> [(name: KeyName, value: String)] {
        fileContents.split(separator: "\n").compactMap { line in
            let parts = line.split(separator: "=", maxSplits: 1).map { $0.trimmingCharacters(in: .whitespaces) }
            guard parts.count == 2, !parts[1].isEmpty, let keyName = KeyName(rawValue: parts[0]) else { return nil }
            switch keyName {
            case .openRouter, .notion, .savedScreenEye, .conversationKey: return nil
            case .assemblyAI, .thambiCloud, .chatIdentity: return (keyName, parts[1])
            }
        }
    }
}
