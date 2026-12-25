//
//  SealedFile.swift
//  leanring-buddy
//
//  How a sealed file looks on the disk: the 8 bytes "THAMBI1\n", a nonce of 12 bytes, the sealed
//  text, and a tag of 16 bytes that shows whether anything was changed. AES-256-GCM, with the
//  file's name sealed in, so one file can't be put in the place of another. Windows writes the
//  same (Core/Privacy/SealedFile.cs), and both are tested with Tests/fixtures/sealed.
//
//  Pure: no disk and no Keychain. SealedFiles.swift decides what is sealed, and with which key.
//

import CryptoKit
import Foundation

nonisolated enum SealedFile {
    static let opening = Data("THAMBI1\n".utf8)
    static let keyBytes = 32
    private static let nonceBytes = 12
    private static let tagBytes = 16

    /// Damaged, sealed with another key, or put under another name. Which one can't be told apart.
    struct CannotBeOpened: Error {}

    /// A file without the opening is an old, open one.
    static func isSealed(_ file: Data) -> Bool { file.starts(with: opening) }

    /// `nonce` is only given by tests. Two files must never be sealed with the same one.
    static func seal(_ plain: Data, key: SymmetricKey, name: String, nonce: AES.GCM.Nonce = AES.GCM.Nonce()) throws -> Data {
        let box = try AES.GCM.seal(plain, using: key, nonce: nonce, authenticating: Data(name.utf8))
        return opening + Data(nonce) + box.ciphertext + box.tag
    }

    static func open(_ file: Data, key: SymmetricKey, name: String) throws -> Data {
        guard isSealed(file), file.count >= opening.count + nonceBytes + tagBytes,
              let box = try? AES.GCM.SealedBox(combined: file.dropFirst(opening.count)),
              let plain = try? AES.GCM.open(box, using: key, authenticating: Data(name.utf8)) else { throw CannotBeOpened() }
        return plain
    }
}
