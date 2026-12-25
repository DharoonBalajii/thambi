//
//  ConversationKey.swift
//  leanring-buddy
//
//  Which files Thambi seals (SealedFiles.swift), and their key in the Keychain. The key moves to a
//  new Mac with the rest of the Keychain, so the conversations can still be opened there. It is not
//  sent to iCloud. "Erase everything" deletes it.
//

import Foundation

nonisolated extension SealedFiles {
    static let conversationsFolder = StudyLibraryStore.baseDirectory.appendingPathComponent("Conversations", isDirectory: true)
    static let friendsFolder = StudyLibraryStore.baseDirectory.appendingPathComponent("Friends", isDirectory: true)

    /// Your own name in friends (profile.json) stays open: there is nothing of anyone else in it.
    private static let friendsNames: Set<String> = [
        "friends.json", "messages.json", "online-messages.json", "online-read.json", "online-checked.json", "online-seen.json",
    ]

    static let app = SealedFiles(places: [
        Place(folder: conversationsFolder) { name in
            guard name.lowercased().hasSuffix(".json") else { return nil }
            return UUID(uuidString: String(name.dropLast(5))).map(conversationName)
        },
        Place(folder: friendsFolder) { friendsNames.contains($0) ? $0 : nil },
    ], keys: KeychainSealingKey())

    static func conversationName(_ id: UUID) -> String { "\(id.uuidString).json" }
}

nonisolated struct KeychainSealingKey: SealingKeyStore {
    /// A test run with a folder of its own has a key of its own. Any other test run has none to
    /// give: the real files may be there, and they must neither be opened nor moved aside.
    private var testKey: SealingKeyAnswer? {
        #if DEBUG
        if UserDefaults.standard.string(forKey: "ThambiDebugLibraryDirectory") != nil { return .found(Data(repeating: 7, count: SealedFile.keyBytes)) }
        #endif
        return ThambiKeychain.isOffLimits ? .unavailable : nil
    }

    func look() -> SealingKeyAnswer {
        if let testKey { return testKey }
        switch ThambiKeychain.lookup(.conversationKey) {
        case .found(let text):
            // Something that is not a key opens nothing: the same as none.
            guard let key = Data(base64Encoded: text), key.count == SealedFile.keyBytes else { return .missing }
            return .found(key)
        case .missing: return .missing
        case .unavailable: return .unavailable
        }
    }

    func add(_ key: Data) {
        guard testKey == nil else { return }
        let text = key.base64EncodedString()
        if !ThambiKeychain.addConversationKey(text), look() == .missing {
            // There is an entry, and no key in it.
            ThambiKeychain.delete(.conversationKey)
            ThambiKeychain.addConversationKey(text)
        }
    }
}
