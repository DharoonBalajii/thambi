//
//  NotionExport.swift
//  leanring-buddy
//
//  Sends one note to the student's own Notion, when they ask. Off until they connect it: they make
//  an integration in Notion, share one page with it, and paste its key here. The key is kept in the
//  Keychain and goes to api.notion.com only.
//

import Combine
import Foundation
import SwiftUI

@MainActor
final class NotionExport: ObservableObject {
    static let shared = NotionExport()

    enum Phase: Equatable { case idle, sending, sent, failed(String) }

    @Published private(set) var phase = Phase.idle
    @Published private(set) var isConnected = UserDefaults.standard.string(forKey: "notionPageID") != nil

    private var pageID: String? { UserDefaults.standard.string(forKey: "notionPageID") }

    /// Nothing is followed to another address, so the key can't be carried away.
    private final class NoRedirects: NSObject, URLSessionTaskDelegate {
        func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
            completionHandler(nil)
        }
    }
    private lazy var session = URLSession(configuration: .ephemeral, delegate: NoRedirects(), delegateQueue: nil)

    /// Saves the key and page. Returns what is wrong, or nil.
    func connect(key: String, pageLink: String) -> String? {
        let trimmedKey = key.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmedKey.count >= 20, !trimmedKey.contains(" ") else { return "That doesn't look like a Notion key." }
        guard let page = NoteBlocks.notionPageID(from: pageLink) else { return "That doesn't look like a Notion page link." }
        guard ThambiKeychain.save(trimmedKey, for: .notion) else { return "The key couldn't be saved in the Keychain." }
        UserDefaults.standard.set(page, forKey: "notionPageID")
        isConnected = true
        phase = .idle
        return nil
    }

    func disconnect() {
        ThambiKeychain.delete(.notion)
        UserDefaults.standard.removeObject(forKey: "notionPageID")
        isConnected = false
        phase = .idle
    }

    func send(title: String, markdown: String) {
        guard phase != .sending, let pageID, let key = ThambiKeychain.read(.notion) else {
            if phase != .sending { phase = .failed("Connect Notion first.") }
            return
        }
        phase = .sending
        Task {
            do {
                // The title is the page's own, so a heading that repeats it goes.
                var blocks = NoteBlocks.blocks(from: markdown)
                if case .heading(1, let runs)? = blocks.first, runs.map(\.text).joined().hasPrefix(String(title.prefix(40))) { blocks.removeFirst() }
                let requests = NoteBlocks.notionRequests(NoteBlocks.notionJSON(blocks))
                let page = try await request("POST", "pages", key: key, body: [
                    "parent": ["type": "page_id", "page_id": pageID],
                    "properties": ["title": ["title": [["type": "text", "text": ["content": String(title.prefix(200))]]]]],
                    "children": requests.first ?? []
                ])
                guard let newPage = page["id"] as? String, NoteBlocks.notionPageID(from: newPage) != nil else { throw Problem.message("Notion's answer couldn't be read.") }
                for more in requests.dropFirst() { _ = try await request("PATCH", "blocks/\(newPage)/children", key: key, body: ["children": more]) }
                phase = .sent
            } catch Problem.message(let text) {
                phase = .failed(text)
            } catch {
                phase = .failed("Couldn't reach Notion. Check your internet and try again.")
            }
        }
    }

    private enum Problem: Error { case message(String) }

    private func request(_ method: String, _ path: String, key: String, body: [String: Any]) async throws -> [String: Any] {
        guard let url = URL(string: "https://api.notion.com/v1/\(path)") else { throw Problem.message("Notion's answer couldn't be read.") }
        var request = URLRequest(url: url, timeoutInterval: 30)
        request.httpMethod = method
        request.setValue("Bearer \(key)", forHTTPHeaderField: "Authorization")
        request.setValue("2022-06-28", forHTTPHeaderField: "Notion-Version")
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try JSONSerialization.data(withJSONObject: body)
        let (data, response) = try await session.data(for: request)
        switch (response as? HTTPURLResponse)?.statusCode ?? 0 {
        case 200: return (try? JSONSerialization.jsonObject(with: data) as? [String: Any]) ?? [:]
        case 401: throw Problem.message("Notion didn't accept the key. Connect again.")
        case 403, 404: throw Problem.message("Notion can't see that page. Share the page with your integration.")
        case 429: throw Problem.message("Notion is busy. Try again in a minute.")
        default: throw Problem.message("Notion couldn't take this note.")
        }
    }
}

/// Where the student connects their own Notion.
struct NotionConnectSheet: View {
    @ObservedObject var notion: NotionExport
    let onDone: () -> Void

    @State private var key = ""
    @State private var link = ""
    @State private var problem: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Connect Notion").font(DS.font(17, .semibold)).foregroundColor(DS.Colors.textPrimary)
            Text("1. In Notion, open Settings, Connections, Develop integrations, and make an internal integration.\n2. Open the page your notes should go under, choose Connections in its menu and add the integration.\n3. Paste the integration's key and the page's link here.")
                .font(DS.font(13)).foregroundColor(DS.Colors.textSecondary).fixedSize(horizontal: false, vertical: true)
            field { SecureField("Integration key", text: $key).accessibilityLabel("Integration key") }
            field { TextField("Link to the page", text: $link).accessibilityLabel("Link to the page") }
            Text("The key is kept in this Mac's Keychain. A note goes to Notion only when you choose Send to Notion.")
                .font(DS.font(12)).foregroundColor(DS.Colors.textTertiary).fixedSize(horizontal: false, vertical: true)
            if let problem { Text(problem).font(DS.font(12)).foregroundColor(DS.Colors.destructiveText) }
            HStack {
                if notion.isConnected { WindowButton(title: "Disconnect") { notion.disconnect(); onDone() } }
                Spacer()
                WindowButton(title: "Cancel", action: onDone).keyboardShortcut(.cancelAction)
                WindowButton(title: "Connect", prominence: .primary, isEnabled: !key.isEmpty && !link.isEmpty) {
                    problem = notion.connect(key: key, pageLink: link)
                    if problem == nil { key = ""; onDone() }
                }
            }
        }
        .padding(22).frame(width: 480).background(DS.Colors.surface1)
    }

    private func field<Content: View>(@ViewBuilder content: () -> Content) -> some View {
        content()
            .textFieldStyle(.plain).font(DS.font(14)).foregroundColor(DS.Colors.textPrimary)
            .padding(.horizontal, 10).frame(height: 32)
            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.well)
                .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).strokeBorder(DS.Colors.borderStrong, lineWidth: 1)))
    }
}
