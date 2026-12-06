//
//  OnlineChat.swift
//  leanring-buddy
//
//  The rules of online friends chat, with no networking or UI, so they can be unit-tested:
//  friend codes, sealing and opening messages, the safety code two friends compare, and reading
//  the server's live event stream.
//
//  End-to-end encryption: each Mac has its own Curve25519 key pair; the private half never leaves
//  the Keychain. A message is sealed for one friend with a fresh key for that message plus both
//  friends' keys (X25519, HKDF-SHA256, ChaChaPoly), so the Thambi server, which only passes the
//  sealed box on, cannot read it, and the friend knows it came from you. Only text is allowed:
//  anything else that arrives is dropped, never shown or saved.
//

import CryptoKit
import Foundation

nonisolated enum OnlineChat {

    static let maximumTextLength = 2000
    static let protocolVersion: UInt8 = 1
    private static let codeAlphabet = Set("ABCDEFGHJKLMNPQRSTUVWXYZ23456789")

    // MARK: - Friend codes

    /// "k7qm 2xpa", "K7QM2XPA" and "k7qm-2xpa" all become "K7QM-2XPA". Nil when it cannot be a code.
    static func normalizedCode(_ raw: String) -> String? {
        let plain = raw.uppercased().filter { !$0.isWhitespace && $0 != "-" }
        guard plain.count == 8, plain.allSatisfy({ codeAlphabet.contains($0) }) else { return nil }
        return String(plain.prefix(4)) + "-" + String(plain.suffix(4))
    }

    /// A steady colour for a friend's avatar, from their code.
    static func avatarID(for code: String) -> UUID {
        let digest = Array(SHA256.hash(data: Data(code.utf8)))
        return UUID(uuid: (digest[0], digest[1], digest[2], digest[3], digest[4], digest[5], digest[6], digest[7],
                           digest[8], digest[9], digest[10], digest[11], digest[12], digest[13], digest[14], digest[15]))
    }

    static func cleanedText(_ raw: String) -> String? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        return String(trimmed.prefix(maximumTextLength))
    }

    // MARK: - Keys

    static func keyString(_ key: Curve25519.KeyAgreement.PublicKey) -> String {
        key.rawRepresentation.base64EncodedString()
    }

    static func publicKey(_ text: String?) -> Curve25519.KeyAgreement.PublicKey? {
        guard let text, let data = Data(base64Encoded: text), data.count == 32 else { return nil }
        return try? Curve25519.KeyAgreement.PublicKey(rawRepresentation: data)
    }

    static func privateKey(_ text: String?) -> Curve25519.KeyAgreement.PrivateKey? {
        guard let text, let data = Data(base64Encoded: text), data.count == 32 else { return nil }
        return try? Curve25519.KeyAgreement.PrivateKey(rawRepresentation: data)
    }

    /// Twelve digits both friends see the same, made from both public keys. If they match when
    /// read out in person or on a call, nobody (the server included) is in the middle.
    static func safetyCode(_ keyA: String, _ keyB: String) -> String {
        let ordered = [keyA, keyB].sorted().joined(separator: "|")
        let digest = Array(SHA256.hash(data: Data(("thambi-safety-v1|" + ordered).utf8)))
        let number = digest.prefix(8).reduce(UInt64(0)) { $0 << 8 | UInt64($1) } % 1_000_000_000_000
        let digits = String(format: "%012llu", number)
        return stride(from: 0, to: 12, by: 4).map { start in
            let from = digits.index(digits.startIndex, offsetBy: start)
            return String(digits[from..<digits.index(from, offsetBy: 4)])
        }.joined(separator: " ")
    }

    // MARK: - Sealing

    struct Payload: Codable, Equatable {
        var v: Int
        var type: String
        var id: String
        var text: String
        var at: Double
    }

    enum ChatError: Error, Equatable {
        case empty, tooLong, unreadable, notText
    }

    private static func messageKey(ikm: Data, salt: Data) -> SymmetricKey {
        HKDF<SHA256>.deriveKey(inputKeyMaterial: SymmetricKey(data: ikm), salt: salt, info: Data("thambi-chat-v1".utf8), outputByteCount: 32)
    }

    private static func bytes(_ secret: SharedSecret) -> Data { secret.withUnsafeBytes { Data($0) } }

    /// Seals one text message for one friend. The box is base64 text, ready to send.
    static func seal(text: String, id: String, at: Date, from me: Curve25519.KeyAgreement.PrivateKey, myCode: String,
                     to friend: Curve25519.KeyAgreement.PublicKey, friendCode: String) throws -> String {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { throw ChatError.empty }
        guard trimmed.count <= maximumTextLength else { throw ChatError.tooLong }
        var plain = try JSONEncoder().encode(Payload(v: 1, type: "text", id: id, text: trimmed, at: at.timeIntervalSince1970))
        // Pad to a multiple of 128 bytes so the box's size says little about the message's length.
        plain.append(contentsOf: [UInt8](repeating: 0x20, count: (128 - plain.count % 128) % 128))

        let oneTime = Curve25519.KeyAgreement.PrivateKey()
        let ikm = bytes(try oneTime.sharedSecretFromKeyAgreement(with: friend)) + bytes(try me.sharedSecretFromKeyAgreement(with: friend))
        let salt = oneTime.publicKey.rawRepresentation + me.publicKey.rawRepresentation + friend.rawRepresentation
        let sealed = try ChaChaPoly.seal(plain, using: messageKey(ikm: ikm, salt: salt), authenticating: Data("\(myCode)>\(friendCode)".utf8))
        return (Data([protocolVersion]) + oneTime.publicKey.rawRepresentation + sealed.combined).base64EncodedString()
    }

    /// Opens a box from a friend. Throws unless it was sealed by that friend, for this Mac, and holds
    /// nothing but text of an allowed length.
    static func open(box: String, to me: Curve25519.KeyAgreement.PrivateKey, myCode: String,
                     from friend: Curve25519.KeyAgreement.PublicKey, friendCode: String) throws -> Payload {
        guard box.count <= 12_000, let data = Data(base64Encoded: box), data.count >= 1 + 32 + 12 + 16,
              data.first == protocolVersion,
              let oneTime = try? Curve25519.KeyAgreement.PublicKey(rawRepresentation: data.subdata(in: 1..<33)) else { throw ChatError.unreadable }
        do {
            let ikm = bytes(try me.sharedSecretFromKeyAgreement(with: oneTime)) + bytes(try me.sharedSecretFromKeyAgreement(with: friend))
            let salt = oneTime.rawRepresentation + friend.rawRepresentation + me.publicKey.rawRepresentation
            let sealed = try ChaChaPoly.SealedBox(combined: data.subdata(in: 33..<data.count))
            let plain = try ChaChaPoly.open(sealed, using: messageKey(ikm: ikm, salt: salt), authenticating: Data("\(friendCode)>\(myCode)".utf8))
            let payload = try JSONDecoder().decode(Payload.self, from: plain)
            guard payload.v == 1, payload.type == "text" else { throw ChatError.notText }
            let text = payload.text.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !text.isEmpty, text.count <= maximumTextLength, payload.id.count <= 64 else { throw ChatError.notText }
            return Payload(v: 1, type: "text", id: payload.id, text: text, at: payload.at)
        } catch let error as ChatError {
            throw error
        } catch {
            throw ChatError.unreadable
        }
    }

    /// The time a message shows: the one the friend sealed in (the server can't change it), but
    /// never later than the server got it and never more than about a week before. Anything
    /// outside that uses the server's time.
    static func shownTime(sealed: Double, server: Date) -> Date {
        guard sealed.isFinite else { return server }
        let claimed = Date(timeIntervalSince1970: sealed)
        guard claimed <= server.addingTimeInterval(60), claimed >= server.addingTimeInterval(-8 * 86_400) else { return server }
        return min(claimed, server)
    }

    // MARK: - What the server sends

    struct Me: Codable, Equatable {
        var code: String
        var name: String
        var show_online: Bool
    }

    struct Person: Codable, Equatable, Identifiable {
        var code: String
        var name: String
        /// "friend", "incoming" (they asked you) or "outgoing" (you asked them).
        var state: String
        var public_key: String?
        var online: Bool
        var last_seen: String?
        var id: String { code }
    }

    struct FriendList: Codable, Equatable {
        var me: Me
        var people: [Person]
    }

    struct Incoming: Codable, Equatable {
        var id: String
        var from: String
        var box: String
        var sent_at: String
    }

    struct Presence: Codable, Equatable {
        var code: String
        var online: Bool
        var last_seen: String?
    }

    struct SendResult: Codable {
        var id: String
        var sent_at: String
        var delivered: Bool
    }

    enum Event: Equatable {
        case hello(FriendList)
        case friendsChanged
        case presence(Presence)
        case message(Incoming)
    }

    /// Reads the live stream line by line. Each event is "event: name" then one "data: {...}" line,
    /// so it does not rely on blank lines (which some line readers skip).
    struct EventReader {
        private var name: String?

        mutating func read(line raw: String) -> Event? {
            let line = raw.hasSuffix("\r") ? String(raw.dropLast()) : raw
            if line.hasPrefix(":") || line.isEmpty { return nil }
            if line.hasPrefix("event:") {
                name = line.dropFirst(6).trimmingCharacters(in: .whitespaces)
                return nil
            }
            guard line.hasPrefix("data:"), let eventName = name else { return nil }
            name = nil
            let data = Data(line.dropFirst(5).trimmingCharacters(in: .whitespaces).utf8)
            let decoder = JSONDecoder()
            switch eventName {
            case "hello": return (try? decoder.decode(FriendList.self, from: data)).map(Event.hello)
            case "friends": return .friendsChanged
            case "presence": return (try? decoder.decode(Presence.self, from: data)).map(Event.presence)
            case "message": return (try? decoder.decode(Incoming.self, from: data)).map(Event.message)
            default: return nil
            }
        }
    }

    /// One answer to a poll: the same events the live stream sends, as a list.
    static func pollEvents(_ data: Data) -> [Event]? {
        guard let object = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let list = object["events"] as? [[String: Any]] else { return nil }
        let decoder = JSONDecoder()
        return list.compactMap { item in
            guard let name = item["event"] as? String, let body = item["data"],
                  let data = try? JSONSerialization.data(withJSONObject: body) else { return nil }
            switch name {
            case "hello": return (try? decoder.decode(FriendList.self, from: data)).map(Event.hello)
            case "friends": return .friendsChanged
            case "presence": return (try? decoder.decode(Presence.self, from: data)).map(Event.presence)
            case "message": return (try? decoder.decode(Incoming.self, from: data)).map(Event.message)
            default: return nil
            }
        }
    }

    /// Cloudflare quick tunnels (and some proxies) hold a stream back until it ends, so through
    /// them the app polls instead of keeping a live stream open.
    static func usesPolling(server: String) -> Bool {
        guard let host = ThambiCloud.messagesURL(server: server)?.host?.lowercased() else { return false }
        return host == "trycloudflare.com" || host.hasSuffix(".trycloudflare.com")
    }

    // MARK: - Addresses and words

    /// "https://server/v1/chat/<path>" from the same server address the answers use.
    static func url(server: String, path: String) -> URL? {
        guard let messages = ThambiCloud.messagesURL(server: server) else { return nil }
        let base = messages.absoluteString.dropLast("/v1/messages".count)
        return URL(string: base + "/v1/chat/" + path)
    }

    static func serverDate(_ text: String?) -> Date? {
        guard let text else { return nil }
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return formatter.date(from: text) ?? ISO8601DateFormatter().date(from: text)
    }

    /// "Online", "Seen 5 min ago", "Offline".
    static func statusLine(_ person: Person, now: Date = Date()) -> String {
        if person.online { return "Online" }
        if let seen = serverDate(person.last_seen) { return "Seen \(StudySocial.agoLabel(seen, now: now))" }
        return "Offline"
    }
}
