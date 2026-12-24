//
//  WhatLeavesPage.swift
//  leanring-buddy
//
//  "What leaves this Mac": private mode, then one row for each reason Thambi opens a connection,
//  saying what is sent, to whom, and when that last happened. The switches are the same settings
//  the menu bar panel and the Friends page change, never copies of them. The reasons and their
//  words are in NetworkDoor.swift.
//

import SwiftUI

/// "Private mode is now off because you turned on online friends", over whatever page is open.
struct PrivateModeNoticeBar: View {
    let text: String
    let onOpen: () -> Void
    let onClose: () -> Void

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous)
        HStack(spacing: 12) {
            Text(text)
                .font(DS.Text.body)
                .foregroundColor(DS.Colors.textPrimary)
                .fixedSize(horizontal: false, vertical: true)
            WindowButton(title: "See what leaves", action: onOpen)
            WindowButton(title: "Close", prominence: .plain, action: onClose)
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
        .background(shape.fill(DS.Colors.background))
        .overlay(shape.strokeBorder(DS.Colors.borderStrong, lineWidth: 1))
        .shadow(color: .black.opacity(0.12), radius: 10, y: 3)
        .frame(maxWidth: 640)
    }
}

struct WhatLeavesPage: View {
    @ObservedObject var social: StudySocialStore
    @Binding var page: MainWindowPage

    @ObservedObject private var privateMode = PrivateModeControl.shared
    @ObservedObject private var online = OnlineChatStore.shared
    @State private var hearingNote: String?
    @State private var copyingService: String?

    var body: some View {
        VStack(spacing: 0) {
            PageHeader(title: "What leaves this Mac", subtitle: "Everything Thambi sends, and to whom") { EmptyView() }
            ScrollView {
                VStack(alignment: .leading, spacing: 24) {
                    Text(NetworkDoor.pageIntroduction)
                        .font(DS.Text.body)
                        .foregroundColor(DS.Colors.textSecondary)
                        .fixedSize(horizontal: false, vertical: true)
                    privateModeSection
                    rows
                    if let copyingService {
                        Label(CloudFolder.warning(service: copyingService), systemImage: "icloud")
                            .font(DS.Text.body)
                            .foregroundColor(DS.Colors.textPrimary)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                }
                .pageContent(maxWidth: DS.Layout.readableWidth)
            }
        }
        .task {
            hearingNote = AppleSpeechTranscriptionProvider.hearingNote()
            copyingService = await Self.serviceCopyingTheDataFolder()
        }
    }

    // MARK: Private mode

    private var privateModeSection: some View {
        panel {
            HStack(alignment: .top, spacing: 16) {
                VStack(alignment: .leading, spacing: 4) {
                    Text(PrivateMode.title).font(DS.Text.headline).foregroundColor(DS.Colors.textPrimary)
                    detail(PrivateMode.explanation)
                    detail(PrivateMode.stillWorks)
                    if let notice = privateMode.notice {
                        Text(notice)
                            .font(DS.Text.callout)
                            .foregroundColor(DS.Colors.textPrimary)
                            .fixedSize(horizontal: false, vertical: true)
                            .padding(.top, 4)
                    }
                }
                Spacer(minLength: 0)
                switchControl(PrivateMode.title, isOn: Binding(get: { privateMode.isOn }, set: { privateMode.setOn($0) }))
            }
            .padding(16)
        }
    }

    // MARK: Rows

    /// A model on this Mac is not in shipped builds, so its row would only raise a question.
    private var purposes: [NetworkDoor.Purpose] {
        NetworkDoor.Purpose.allCases.filter { $0 != .localModel || ThambiFeatures.answersOnThisMac }
    }

    private var rows: some View {
        // "5 minutes ago" goes on counting while the page is open.
        TimelineView(.periodic(from: .now, by: 15)) { _ in
            panel {
                ForEach(purposes, id: \.self) { purpose in
                    if purpose != purposes.first { Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1) }
                    row(purpose).padding(16)
                }
            }
        }
    }

    private func row(_ purpose: NetworkDoor.Purpose) -> some View {
        HStack(alignment: .top, spacing: 16) {
            VStack(alignment: .leading, spacing: 4) {
                Text(NetworkDoor.title(purpose)).font(DS.Text.headline).foregroundColor(DS.Colors.textPrimary)
                detail(NetworkDoor.sentence(purpose, sendsToPhone: privateMode.isOpen(.phoneSync)))
                if let extra = extraSentence(purpose) { detail(extra) }
                Text(NetworkDoor.lastUsedText(NetworkUseLog.lastUsed(purpose), now: Date()))
                    .font(DS.Text.callout)
                    .foregroundColor(DS.Colors.textTertiary)
            }
            .accessibilityElement(children: .combine)
            Spacer(minLength: 0)
            control(purpose).frame(width: 190, alignment: .topTrailing)
        }
    }

    /// Something that is true only with the settings as they are now.
    private func extraSentence(_ purpose: NetworkDoor.Purpose) -> String? {
        switch purpose {
        case .answers where privateMode.isOpen(.cloudTidying):
            return "Words you type by voice go too, because Tidy up is set to AI."
        case .speech where !privateMode.isOpen(.cloudHearing):
            return hearingNote ?? "Off. Your questions are heard on this Mac."
        default:
            return nil
        }
    }

    @ViewBuilder
    private func control(_ purpose: NetworkDoor.Purpose) -> some View {
        switch purpose {
        case .speech:
            // The one switch that keeps something here when it is on, so it says its own name.
            VStack(alignment: .trailing, spacing: 6) {
                switchControl(HearingOnDevice.title, isOn: Binding(
                    get: { !privateMode.isOpen(.cloudHearing) },
                    set: { privateMode.set(.cloudHearing, open: !$0) }
                ))
                Text(HearingOnDevice.title)
                    .font(DS.Text.callout)
                    .foregroundColor(DS.Colors.textSecondary)
                    .accessibilityHidden(true)
            }
            .help(HearingOnDevice.explanation)
        case .friends where !online.isEnabled && !(online.hasJoined && online.hasCloud):
            WindowButton(title: "Set up in Friends") { openFriends("online") }
        case .friends:
            itemSwitch(.onlineFriends, purpose)
        case .localNetwork where !social.isSetUp:
            WindowButton(title: "Set up in Friends") { openFriends("nearby") }
        case .localNetwork:
            itemSwitch(.wifiFriends, purpose)
        case .crashReports:
            itemSwitch(.crashReports, purpose)
        case .phone where privateMode.isOpen(.phoneSync):
            itemSwitch(.phoneSync, purpose)
        case .phone:
            VStack(alignment: .trailing, spacing: 6) {
                WindowButton(title: "Connect phone") {
                    NotificationCenter.default.post(name: ConnectPhoneWindowController.openNotification, object: nil)
                }
                reason(purpose)
            }
        case .answers, .signIn, .voiceModel, .localModel:
            reason(purpose)
        }
    }

    private func openFriends(_ mode: String) {
        UserDefaults.standard.set(mode, forKey: "friendsPageMode")
        page = .friends
    }

    // MARK: Pieces

    private func panel<Content: View>(@ViewBuilder _ content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 0) { content() }
            .frame(maxWidth: .infinity, alignment: .leading)
            .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
    }

    private func detail(_ text: String) -> some View {
        Text(text).font(DS.Text.body).foregroundColor(DS.Colors.textSecondary).fixedSize(horizontal: false, vertical: true)
    }

    private func reason(_ purpose: NetworkDoor.Purpose) -> some View {
        Text(NetworkDoor.withoutSwitch(purpose) ?? "")
            .font(DS.Text.callout)
            .foregroundColor(DS.Colors.textTertiary)
            .multilineTextAlignment(.trailing)
    }

    private func itemSwitch(_ item: PrivateMode.Item, _ purpose: NetworkDoor.Purpose) -> some View {
        switchControl(NetworkDoor.title(purpose), isOn: Binding(get: { privateMode.isOpen(item) }, set: { privateMode.set(item, open: $0) }))
    }

    private func switchControl(_ label: String, isOn: Binding<Bool>) -> some View {
        Toggle(label, isOn: isOn)
            .labelsHidden()
            .toggleStyle(.switch)
            .controlSize(.small)
            .tint(DS.Colors.accent)
    }

    // MARK: The data folder

    /// Looks only at Thambi's own folder, so macOS has no reason to ask the student for anything.
    /// Off the main thread: following links can wait for a slow disk.
    private static func serviceCopyingTheDataFolder() async -> String? {
        let base = StudyLibraryStore.baseDirectory
        return await Task.detached(priority: .utility) {
            let folder = base.resolvingSymlinksInPath()
            return CloudFolder.service(
                copying: folder.path,
                home: FileManager.default.homeDirectoryForCurrentUser.resolvingSymlinksInPath().path,
                isKeptInICloud: (try? folder.resourceValues(forKeys: [.isUbiquitousItemKey]))?.isUbiquitousItem == true
            )
        }.value
    }
}
