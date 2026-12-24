//
//  OnlineFriendsView.swift
//  leanring-buddy
//
//  The "Online" half of the Friends page: friends anywhere, through the Thambi server. Text only,
//  end-to-end encrypted, with who is online right now. The "Same Wi-Fi" half is FriendsPage's own.
//

import AppKit
import SwiftUI

struct OnlineFriendsView: View {
    @ObservedObject var chat: OnlineChatStore

    @State private var selectedCode: String?
    @State private var draftName = ""
    @State private var codeToAdd = ""
    @State private var addProblem: String?
    @State private var isAdding = false
    @State private var copied = false

    var body: some View {
        Group {
            if !chat.hasCloud {
                needsCloud
            } else if !chat.isEnabled {
                welcome
            } else {
                HStack(spacing: 0) {
                    peopleColumn.frame(width: 290)
                    Rectangle().fill(DS.Colors.borderSubtle).frame(width: 1)
                    if let code = selectedCode, let person = chat.person(code), person.state == "friend" {
                        OnlineConversationView(person: person, chat: chat).id(person.code)
                    } else {
                        noConversation
                    }
                }
                .clipShape(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
                .padding(.horizontal, DS.Layout.pageGutter)
                .padding(.bottom, 22)
            }
        }
        .onAppear {
            draftName = chat.name
            if selectedCode == nil { selectedCode = chat.friends.first?.code }
        }
        .onChange(of: chat.people) { _, _ in
            if chat.person(selectedCode ?? "")?.state != "friend" { selectedCode = chat.friends.first?.code }
        }
    }

    // MARK: Before it is on

    private var needsCloud: some View {
        centred(icon: "icloud.slash", title: "Online friends needs Thambi Cloud",
                text: "Set up Thambi Cloud in the menu bar panel with the server address and access token you were given. Then come back here.")
    }

    private var welcome: some View {
        VStack(spacing: 14) {
            Spacer()
            Image(systemName: "lock.shield")
                .font(.system(size: 40, weight: .light))
                .foregroundColor(DS.Colors.textTertiary)
            Text("Chat with friends anywhere")
                .font(DS.font(22, .semibold))
                .foregroundColor(DS.Colors.textPrimary)
            Text("Message friends who use Thambi and see when they're online. Messages are encrypted on your Mac and only your friend's Mac can open them. The server passes them on but can't read them.")
                .font(DS.font(14))
                .foregroundColor(DS.Colors.textSecondary)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 480)
            HStack(spacing: 8) {
                TextField("Your name", text: $draftName)
                    .textFieldStyle(.plain)
                    .font(DS.font(14))
                    .foregroundColor(DS.Colors.textPrimary)
                    .padding(.horizontal, 12)
                    .frame(width: 200, height: 32)
                    .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.well))
                    .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).strokeBorder(DS.Colors.borderStrong, lineWidth: 1))
                    .onSubmit { chat.turnOn(name: draftName) }
                    .accessibilityLabel("Your name, as friends will see it")
                WindowButton(title: "Turn on", prominence: .primary, isEnabled: !StudySocial.cleanedName(draftName).isEmpty) { chat.turnOn(name: draftName) }
            }
            .padding(.top, 6)
            Text("Text only: no pictures, files or voice. The server keeps your name, a friend code, who your friends are, and sealed messages until your friend's Mac collects them (at most 7 days). You can hide when you're online.")
                .font(DS.font(12))
                .foregroundColor(DS.Colors.textTertiary)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 480)
            Spacer()
        }
        .frame(maxWidth: .infinity)
        .padding(.horizontal, DS.Layout.pageGutter)
    }

    private func centred(icon: String, title: String, text: String) -> some View {
        VStack(spacing: 12) {
            Spacer()
            Image(systemName: icon)
                .font(.system(size: 36, weight: .light))
                .foregroundColor(DS.Colors.textTertiary)
            Text(title)
                .font(DS.font(18, .semibold))
                .foregroundColor(DS.Colors.textPrimary)
            Text(text)
                .font(DS.font(13))
                .foregroundColor(DS.Colors.textSecondary)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 440)
            Spacer()
        }
        .frame(maxWidth: .infinity)
    }

    // MARK: People

    private var peopleColumn: some View {
        VStack(spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 4) {
                    myCode
                    addFriend

                    if !chat.incoming.isEmpty {
                        sectionTitle("Requests")
                        ForEach(chat.incoming) { person in
                            HStack(spacing: 10) {
                                FriendAvatar(name: person.name, id: OnlineChat.avatarID(for: person.code), isOnline: false)
                                Text("\(person.name) wants to be friends")
                                    .font(DS.font(13))
                                    .foregroundColor(DS.Colors.textPrimary)
                                    .fixedSize(horizontal: false, vertical: true)
                                Spacer(minLength: 4)
                            }
                            .padding(.horizontal, 10)
                            HStack(spacing: 8) {
                                WindowButton(title: "Accept", prominence: .primary) {
                                    Task { await chat.answer(person, accept: true); selectedCode = person.code }
                                }
                                WindowButton(title: "Decline") { Task { await chat.answer(person, accept: false) } }
                            }
                            .padding(.leading, 56)
                            .padding(.bottom, 8)
                        }
                    }

                    sectionTitle("Friends")
                    if chat.friends.isEmpty {
                        Text("No friends yet. Send your code to a friend, or add theirs above.")
                            .font(DS.font(12))
                            .foregroundColor(DS.Colors.textTertiary)
                            .fixedSize(horizontal: false, vertical: true)
                            .padding(.horizontal, 10)
                            .padding(.bottom, 8)
                    }
                    ForEach(chat.friends) { person in
                        OnlineFriendRow(person: person, unread: chat.unreadCount(from: person.code), isSelected: selectedCode == person.code) {
                            selectedCode = person.code
                        }
                        .contextMenu {
                            Button("Remove friend", role: .destructive) { Task { await chat.remove(person) } }
                        }
                    }

                    if !chat.outgoing.isEmpty {
                        sectionTitle("Waiting for them to accept")
                        ForEach(chat.outgoing) { person in
                            HStack(spacing: 10) {
                                FriendAvatar(name: person.name, id: OnlineChat.avatarID(for: person.code), isOnline: false, size: 28)
                                Text(person.name)
                                    .font(DS.font(13))
                                    .foregroundColor(DS.Colors.textSecondary)
                                    .lineLimit(1)
                                Spacer(minLength: 4)
                                WindowButton(title: "Cancel", prominence: .plain) { Task { await chat.remove(person) } }
                            }
                            .padding(.horizontal, 10)
                            .frame(height: 40)
                        }
                    }
                }
                .padding(8)
            }
            Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
            footer
        }
        .background(DS.Colors.surface1)
    }

    private var myCode: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("Your friend code")
                .font(DS.font(12, .medium))
                .foregroundColor(DS.Colors.textTertiary)
            HStack(spacing: 8) {
                Text(chat.me?.code ?? "Connecting")
                    .font(.system(size: 18, weight: .semibold, design: .monospaced))
                    .foregroundColor(chat.me == nil ? DS.Colors.textTertiary : DS.Colors.textPrimary)
                    .textSelection(.enabled)
                Spacer()
                if let code = chat.me?.code {
                    WindowButton(title: copied ? "Copied" : "Copy", systemImage: copied ? "checkmark" : "doc.on.doc") {
                        NSPasteboard.general.clearContents()
                        NSPasteboard.general.setString(code, forType: .string)
                        // Asks clipboard managers not to keep it (nspasteboard.org). Only for keys
                        // and codes: a copied note is meant to be found again.
                        NSPasteboard.general.setString("", forType: NSPasteboard.PasteboardType("org.nspasteboard.ConcealedType"))
                        copied = true
                        Task { try? await Task.sleep(for: .seconds(2)); copied = false }
                    }
                }
            }
        }
        .padding(10)
        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).fill(DS.Colors.surface2))
        .padding(.bottom, 6)
    }

    private var addFriend: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 8) {
                TextField("Friend's code", text: $codeToAdd)
                    .textFieldStyle(.plain)
                    .font(.system(size: 13, design: .monospaced))
                    .foregroundColor(DS.Colors.textPrimary)
                    .padding(.horizontal, 10)
                    .frame(height: 30)
                    .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.well))
                    .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).strokeBorder(DS.Colors.borderStrong, lineWidth: 1))
                    .onSubmit(add)
                    .accessibilityLabel("A friend's code")
                WindowButton(title: isAdding ? "Adding" : "Add", isEnabled: !isAdding && !codeToAdd.trimmingCharacters(in: .whitespaces).isEmpty, action: add)
            }
            if let addProblem {
                Text(addProblem)
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.warningText)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
        .padding(.horizontal, 2)
        .padding(.bottom, 4)
    }

    private func add() {
        let code = codeToAdd
        isAdding = true
        Task {
            addProblem = await chat.addFriend(code: code)
            if addProblem == nil { codeToAdd = "" }
            isAdding = false
        }
    }

    private var footer: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 6) {
                Circle().fill(connectionColor).frame(width: 7, height: 7)
                Text(connectionText)
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.textTertiary)
                    .lineLimit(1)
                Spacer()
            }
            .accessibilityElement(children: .combine)
            Toggle("Show when I'm online", isOn: Binding(get: { chat.showOnline }, set: { chat.setShowOnline($0) }))
                .toggleStyle(.switch)
                .controlSize(.mini)
                .font(DS.font(12))
                .tint(DS.Colors.accent)
            HStack {
                Spacer()
                WindowButton(title: "Turn off", prominence: .plain) { chat.turnOff() }
            }
        }
        .padding(10)
    }

    private var connectionText: String {
        switch chat.connection {
        case .off: return "Off"
        case .connecting: return "Connecting"
        case .live: return "Connected, encrypted end to end"
        case .problem(let text): return text
        }
    }

    private var connectionColor: Color {
        switch chat.connection {
        case .live: return DS.Colors.success
        case .problem: return DS.Colors.warning
        default: return DS.Colors.textTertiary
        }
    }

    private func sectionTitle(_ title: String) -> some View {
        Text(title)
            .font(DS.font(12, .medium))
            .foregroundColor(DS.Colors.textTertiary)
            .padding(.horizontal, 10)
            .padding(.top, 12)
            .padding(.bottom, 4)
    }

    private var noConversation: some View {
        VStack(spacing: 10) {
            Image(systemName: "lock.fill")
                .font(.system(size: 28, weight: .light))
                .foregroundColor(DS.Colors.textTertiary)
            Text(chat.friends.isEmpty ? "Add a friend to start" : "Choose a friend")
                .font(DS.font(16, .semibold))
                .foregroundColor(DS.Colors.textPrimary)
            Text("Only you and your friend can read what you write here.")
                .font(DS.font(13))
                .foregroundColor(DS.Colors.textTertiary)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(DS.Colors.background)
    }
}

private struct OnlineFriendRow: View {
    let person: OnlineChat.Person
    let unread: Int
    let isSelected: Bool
    let action: () -> Void

    @State private var isHovered = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 10) {
                FriendAvatar(name: person.name, id: OnlineChat.avatarID(for: person.code), isOnline: person.online)
                VStack(alignment: .leading, spacing: 1) {
                    Text(person.name)
                        .font(DS.font(13, isSelected || unread > 0 ? .semibold : .medium))
                        .foregroundColor(DS.Colors.textPrimary)
                        .lineLimit(1)
                    Text(OnlineChat.statusLine(person))
                        .font(DS.font(12))
                        .foregroundColor(person.online ? DS.Colors.success : DS.Colors.textTertiary)
                        .lineLimit(1)
                }
                Spacer(minLength: 4)
                if unread > 0 {
                    Text("\(unread)")
                        .font(.system(size: 11, weight: .semibold, design: .monospaced))
                        .foregroundColor(DS.Colors.textOnAccent)
                        .padding(.horizontal, 6)
                        .frame(minWidth: 20, minHeight: 20)
                        .background(Capsule().fill(DS.Colors.accent))
                        .accessibilityLabel("\(unread) unread")
                }
            }
            .padding(.horizontal, 10)
            .frame(height: 52)
            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(isSelected ? DS.Colors.surface3 : (isHovered ? DS.Colors.surface2 : Color.clear)))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { isHovered = $0 }
        .pointerCursor()
    }
}

// MARK: - Conversation

private struct OnlineConversationView: View {
    let person: OnlineChat.Person
    @ObservedObject var chat: OnlineChatStore

    @State private var draft = ""
    @State private var showingSafetyCode = false
    @FocusState private var isComposerFocused: Bool

    private var lines: [OnlineChatStore.Line] { chat.conversation(with: person.code) }
    private var remaining: Int { OnlineChat.maximumTextLength - draft.count }

    var body: some View {
        VStack(spacing: 0) {
            header
            Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
            if chat.keyChanged(person) {
                banner(icon: "exclamationmark.shield", text: "\(person.name)'s safety code changed. They may have a new Mac, or someone may be in the middle. Check the code again before sharing anything private.", color: DS.Colors.warningText)
            }
            ScrollViewReader { proxy in
                ScrollView {
                    LazyVStack(spacing: 10) {
                        if lines.isEmpty {
                            Text("Say hello. Only you and \(person.name) can read this conversation.")
                                .font(DS.font(13))
                                .foregroundColor(DS.Colors.textTertiary)
                                .padding(.top, 40)
                        }
                        ForEach(lines) { line in
                            OnlineBubble(line: line, friendName: person.name) { chat.retry(line) }
                                .id(line.id)
                        }
                    }
                    .padding(16)
                }
                .onAppear {
                    chat.markRead(person.code)
                    if let last = lines.last { proxy.scrollTo(last.id, anchor: .bottom) }
                }
                .onChange(of: lines.count) { _, _ in
                    chat.markRead(person.code)
                    if let last = lines.last { withAnimation(.easeOut(duration: 0.2)) { proxy.scrollTo(last.id, anchor: .bottom) } }
                }
            }
            if let notice = chat.notice {
                banner(icon: "exclamationmark.circle", text: notice, color: DS.Colors.warningText)
                    .onTapGesture { chat.notice = nil }
            }
            composer
        }
        .background(DS.Colors.background)
        .onAppear { isComposerFocused = true }
        .sheet(isPresented: $showingSafetyCode) { safetySheet }
    }

    private var header: some View {
        HStack(spacing: 10) {
            FriendAvatar(name: person.name, id: OnlineChat.avatarID(for: person.code), isOnline: person.online)
            VStack(alignment: .leading, spacing: 1) {
                Text(person.name)
                    .font(DS.font(15, .semibold))
                    .foregroundColor(DS.Colors.textPrimary)
                Text(OnlineChat.statusLine(person))
                    .font(DS.font(12))
                    .foregroundColor(person.online ? DS.Colors.success : DS.Colors.textTertiary)
                    .lineLimit(1)
            }
            Spacer()
            Button { showingSafetyCode = true } label: {
                Label(chat.isChecked(person) ? "Code checked" : "Check safety code", systemImage: chat.isChecked(person) ? "checkmark.shield" : "lock.shield")
                    .font(DS.font(13, .medium))
                    .foregroundColor(chat.isChecked(person) ? DS.Colors.success : DS.Colors.textSecondary)
            }
            .buttonStyle(.plain)
            .pointerCursor()
            .help("Compare a code with \(person.name) to be sure nobody is in the middle")
        }
        .padding(.horizontal, 16)
        .frame(height: 58)
    }

    private func banner(icon: String, text: String, color: Color) -> some View {
        HStack(alignment: .top, spacing: 8) {
            Image(systemName: icon).foregroundColor(color)
            Text(text)
                .font(DS.font(12))
                .foregroundColor(color)
                .fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 8)
        .background(DS.Colors.surface2)
    }

    private var composer: some View {
        VStack(alignment: .trailing, spacing: 4) {
            HStack(alignment: .bottom, spacing: 8) {
                TextField("Message \(person.name)", text: $draft, axis: .vertical)
                    .textFieldStyle(.plain)
                    .font(DS.font(14))
                    .foregroundColor(DS.Colors.textPrimary)
                    .lineLimit(1...5)
                    .focused($isComposerFocused)
                    .onSubmit(send)
                    .onChange(of: draft) { _, value in
                        if value.count > OnlineChat.maximumTextLength { draft = String(value.prefix(OnlineChat.maximumTextLength)) }
                    }
                    .padding(.horizontal, 12)
                    .padding(.vertical, 8)
                    .background(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).fill(DS.Colors.well))
                    .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).strokeBorder(isComposerFocused ? DS.Colors.accent : DS.Colors.borderStrong, lineWidth: 1))
                WindowButton(title: "Send", prominence: .primary, isEnabled: OnlineChat.cleanedText(draft) != nil, action: send)
            }
            if remaining < 200 {
                Text("\(remaining) characters left")
                    .font(DS.font(11))
                    .foregroundColor(DS.Colors.textTertiary)
            }
        }
        .padding(12)
    }

    private func send() {
        guard OnlineChat.cleanedText(draft) != nil else { return }
        chat.send(draft, to: person.code)
        draft = ""
    }

    private var safetySheet: some View {
        VStack(spacing: 16) {
            Image(systemName: "lock.shield")
                .font(.system(size: 32, weight: .light))
                .foregroundColor(DS.Colors.cool)
            Text("Safety code with \(person.name)")
                .font(DS.font(17, .semibold))
                .foregroundColor(DS.Colors.textPrimary)
            Text(chat.safetyCode(for: person) ?? "Not available yet")
                .font(.system(size: 28, weight: .semibold, design: .monospaced))
                .foregroundColor(DS.Colors.textPrimary)
                .textSelection(.enabled)
                .accessibilityLabel(chat.safetyCode(for: person).map { $0.map { String($0) }.joined(separator: " ") } ?? "Not available yet")
            Text("Ask \(person.name) to open this on their Mac and read the code out, in person or on a call. If both Macs show the same 12 digits, nobody can read your messages but the two of you.")
                .font(DS.font(13))
                .foregroundColor(DS.Colors.textSecondary)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 380)
            HStack(spacing: 10) {
                WindowButton(title: "Close") { showingSafetyCode = false }
                WindowButton(title: "The codes match", prominence: .primary, isEnabled: person.public_key != nil) {
                    chat.markChecked(person)
                    showingSafetyCode = false
                }
            }
        }
        .padding(28)
        .frame(width: 460)
        .background(DS.Colors.background)
    }
}

private struct OnlineBubble: View {
    let line: OnlineChatStore.Line
    let friendName: String
    let retry: () -> Void

    var body: some View {
        HStack {
            if line.isMine { Spacer(minLength: 70) }
            VStack(alignment: line.isMine ? .trailing : .leading, spacing: 4) {
                if line.state == .unreadable {
                    Text("A message from \(friendName) could not be opened on this Mac.")
                        .font(DS.font(13))
                        .italic()
                        .foregroundColor(DS.Colors.textTertiary)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 8)
                        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).strokeBorder(DS.Colors.borderStrong, lineWidth: 1))
                } else {
                    Text(line.text)
                        .font(DS.font(14))
                        .foregroundColor(DS.Colors.textPrimary)
                        .textSelection(.enabled)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 8)
                        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).fill(line.isMine ? DS.Colors.accentSubtle : DS.Colors.surface2))
                }
                HStack(spacing: 6) {
                    Text(footer)
                        .font(DS.font(11))
                        .foregroundColor(line.state == .failed ? DS.Colors.warningText : DS.Colors.textTertiary)
                    if line.state == .failed {
                        Button("Try again", action: retry)
                            .buttonStyle(.plain)
                            .font(DS.font(11, .semibold))
                            .foregroundColor(DS.Colors.accent)
                            .pointerCursor()
                    }
                }
            }
            if !line.isMine { Spacer(minLength: 70) }
        }
    }

    private var footer: String {
        let time = line.at.formatted(.dateTime.hour().minute())
        switch line.state {
        case .sending: return "\(time), sending"
        case .sent: return "\(time), sent"
        case .delivered: return "\(time), delivered"
        case .failed: return "\(time), not sent"
        case .received, .unreadable: return time
        }
    }
}
