//
//  AdminPage.swift
//  leanring-buddy
//
//  The Admin page: how Thambi has been used on this Mac. Answers and cost per day, tokens and
//  how much the cache saved, how long the student waits, errors by kind, the library's size, what is
//  on disk, and buttons to clear it. Everything here is read from this Mac and nothing on it is sent
//  anywhere; the usage records hold counts only (ThambiUsage.swift, TimingLog.swift).
//

import Charts
import SwiftUI

struct AdminPage: View {
    @ObservedObject var library: StudyLibraryStore
    @ObservedObject var chat: StudyChatModel

    enum Range: Int, CaseIterable, Identifiable {
        case week = 7, month = 30, quarter = 90
        var id: Int { rawValue }
        var title: String {
            switch self {
            case .week: return "7 days"
            case .month: return "30 days"
            case .quarter: return "90 days"
            }
        }
    }

    enum PendingClear: Identifiable {
        case usage, conversation, materials
        var id: Self { self }
    }

    @State private var range: Range = .month
    @State private var events: [ThambiUsage.Event] = []
    @State private var timings = TimingLog.Records()
    @State private var storage: StorageSizes?
    @State private var pendingClear: PendingClear?

    private var rangeStart: Date {
        Calendar.current.date(byAdding: .day, value: -(range.rawValue - 1), to: Calendar.current.startOfDay(for: Date())) ?? .distantPast
    }
    private var totals: ThambiUsage.Totals { ThambiUsage.totals(events, since: rangeStart) }
    private var days: [ThambiUsage.Day] { ThambiUsage.days(events, count: range.rawValue, now: Date()) }
    private var errors: [ThambiUsage.ErrorCount] { ThambiUsage.errorCounts(events, since: rangeStart) }
    private var addedMaterials: [StudyMaterial] { library.materials.filter { !library.isSavedByThambi($0) } }

    var body: some View {
        VStack(spacing: 0) {
            PageHeader(title: "Usage", subtitle: "Counted on this Mac, never sent") {
                WindowButton(title: "Show data folder", systemImage: "folder") {
                    NSWorkspace.shared.activateFileViewerSelecting([StudyLibraryStore.baseDirectory])
                }
            }
            ScrollView {
                VStack(alignment: .leading, spacing: 22) {
                    Picker("Period", selection: $range) {
                        ForEach(Range.allCases) { Text($0.title).tag($0) }
                    }
                    .pickerStyle(.segmented)
                    .labelsHidden()
                    .fixedSize()

                    spendLedger
                    facts
                    waits
                    HStack(alignment: .top, spacing: 16) {
                        byKind
                        errorList
                    }
                    HStack(alignment: .top, spacing: 16) {
                        librarySize
                        storageSizes
                    }
                    clearControls
                }
                .pageContent()
            }
        }
        .task { await reload() }
        .onReceive(NotificationCenter.default.publisher(for: ThambiUsageLog.didChangeNotification)) { _ in
            Task { await reload() }
        }
        .onReceive(NotificationCenter.default.publisher(for: TimingStore.didChangeNotification)) { _ in
            Task { timings = await TimingStore.load() }
        }
        .onChange(of: library.materials.count) { _, _ in Task { storage = await StorageSizes.measure() } }
        .confirmationDialog(clearTitle, isPresented: Binding(get: { pendingClear != nil }, set: { if !$0 { pendingClear = nil } }), titleVisibility: .visible) {
            Button(clearButtonTitle, role: .destructive) { performClear() }
            Button("Cancel", role: .cancel) { pendingClear = nil }
        } message: {
            Text(clearMessage)
        }
    }

    private func reload() async {
        events = await ThambiUsageLog.load()
        timings = await TimingStore.load()
        storage = await StorageSizes.measure()
    }

    // MARK: Spend ledger

    /// The cost of each day, in Thambi's blue, with failed answers marked above their day in red.
    private var spendLedger: some View {
        AdminPanel {
            HStack(alignment: .firstTextBaseline, spacing: 10) {
                Text(totals.rupees < 0.01 && totals.answers == 0 ? "₹0" : StudyCost.label(rupees: totals.rupees))
                    .font(DS.font(28, .semibold))
                    .foregroundColor(DS.Colors.textPrimary)
                    .monospacedDigit()
                Text("spent on \(totals.answers) \(totals.answers == 1 ? "answer" : "answers") in the last \(range.title)")
                    .font(DS.font(13))
                    .foregroundColor(DS.Colors.textSecondary)
                Spacer()
            }
            if events.isEmpty {
                Text("Nothing yet. Each answer is counted here as it arrives: when, what it cost and whether it worked, never what was asked.")
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.textTertiary)
                    .frame(maxWidth: .infinity, minHeight: 120, alignment: .center)
                    .multilineTextAlignment(.center)
            } else {
                Chart {
                    ForEach(days, id: \.start) { day in
                        BarMark(x: .value("Day", day.start, unit: .day), y: .value("Cost", day.rupees))
                            .foregroundStyle(DS.Colors.cool)
                            .cornerRadius(2)
                        if day.failures > 0 {
                            PointMark(x: .value("Day", day.start, unit: .day), y: .value("Cost", day.rupees))
                                .symbol(.circle)
                                .symbolSize(28)
                                .foregroundStyle(DS.Colors.destructive)
                                .annotation(position: .top, spacing: 2) {
                                    Text("\(day.failures)")
                                        .font(DS.font(9, .semibold))
                                        .foregroundColor(DS.Colors.destructiveText)
                                }
                        }
                    }
                }
                .chartYAxis {
                    AxisMarks(position: .leading) { value in
                        AxisGridLine().foregroundStyle(DS.Colors.borderSubtle)
                        AxisValueLabel {
                            if let rupees = value.as(Double.self) { Text(String(format: "₹%.2f", rupees)).font(DS.font(10)) }
                        }
                    }
                }
                .chartXAxis {
                    AxisMarks(values: .stride(by: .day, count: range == .week ? 1 : (range == .month ? 5 : 15))) { _ in
                        AxisValueLabel(format: .dateTime.day().month(.abbreviated)).font(DS.font(10))
                    }
                }
                .frame(height: 150)
                .accessibilityLabel("Cost per day for the last \(range.title)")
                HStack(spacing: 14) {
                    legendSwatch(color: DS.Colors.cool, text: "Cost of the day's answers")
                    legendSwatch(color: DS.Colors.destructive, text: "Answers that failed", isDot: true)
                }
            }
        }
    }

    private func legendSwatch(color: Color, text: String, isDot: Bool = false) -> some View {
        HStack(spacing: 6) {
            RoundedRectangle(cornerRadius: isDot ? 4 : 1.5).fill(color).frame(width: 8, height: 8)
            Text(text).font(DS.font(11)).foregroundColor(DS.Colors.textTertiary)
        }
    }

    // MARK: Facts

    private var facts: some View {
        HStack(alignment: .top, spacing: 16) {
            AdminFact(title: "Answers", value: "\(totals.answers)",
                      detail: totals.answers == 0 ? "None in this period" : "\(String(format: "%.1f", totals.averageSeconds)) s on average")
            AdminFact(title: "Per answer", value: totals.answers == 0 ? "–" : StudyCost.label(rupees: totals.averageRupees),
                      detail: "Worked out from token counts")
            AdminFact(title: "Tokens", value: ThambiUsage.compactCount(totals.inputTokens + totals.cachedTokens + totals.outputTokens),
                      detail: "\(ThambiUsage.compactCount(totals.outputTokens)) written by the model")
            AdminFact(title: "From the cache", value: "\(Int((totals.cacheShare * 100).rounded()))%",
                      detail: "Of the prompt, read at a tenth of the price")
            AdminFact(title: "Failed", value: "\(totals.failures)",
                      detail: totals.failures == 0 ? "No failed answers" : "\(Int((totals.failureShare * 100).rounded()))% of questions",
                      isWarning: totals.failures > 0)
        }
    }

    // MARK: Waiting

    /// How long the student waits, over the last questions whatever period is chosen above.
    private var waits: some View {
        let summary = TimingLog.summary(timings)
        return AdminPanel(title: "Speed") {
            VStack(alignment: .leading, spacing: 4) {
                Text(summary.title)
                    .font(DS.font(15, .semibold))
                    .foregroundColor(DS.Colors.textPrimary)
                    .monospacedDigit()
                Text(summary.detail)
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.textTertiary)
            }
            .accessibilityElement(children: .combine)
            ForEach(summary.steps, id: \.title) { AdminRow(title: $0.title, value: $0.value) }
            if !summary.starts.isEmpty {
                if !summary.steps.isEmpty { Divider().overlay(DS.Colors.borderSubtle) }
                ForEach(summary.starts, id: \.title) { AdminRow(title: $0.title, value: $0.value) }
            }
        }
    }

    // MARK: By kind and errors

    private var byKind: some View {
        AdminPanel(title: "What the answers were for") {
            let largest = max(ThambiUsage.Kind.allCases.map { totals.byKind[$0]?.answers ?? 0 }.max() ?? 0, 1)
            ForEach(ThambiUsage.Kind.allCases, id: \.self) { kind in
                let entry = totals.byKind[kind] ?? (0, 0)
                VStack(alignment: .leading, spacing: 4) {
                    HStack {
                        Text(kind.title).font(DS.font(13)).foregroundColor(DS.Colors.textPrimary)
                        Spacer()
                        Text("\(entry.answers) \(entry.answers == 1 ? "answer" : "answers"), \(entry.answers == 0 ? "₹0" : StudyCost.label(rupees: entry.rupees))")
                            .font(DS.mono(11))
                            .foregroundColor(DS.Colors.textSecondary)
                            .monospacedDigit()
                    }
                    GeometryReader { proxy in
                        Capsule().fill(DS.Colors.surface2)
                            .overlay(alignment: .leading) {
                                Capsule().fill(DS.Colors.cool).frame(width: proxy.size.width * CGFloat(entry.answers) / CGFloat(largest))
                            }
                    }
                    .frame(height: 4)
                }
                .accessibilityElement(children: .combine)
            }
            Text("Spoken: push-to-talk. Typed: the Ask page. Practice: quizzes, cards and checking answers.")
                .font(DS.font(11))
                .foregroundColor(DS.Colors.textTertiary)
        }
    }

    private var errorList: some View {
        AdminPanel(title: "Why answers failed") {
            if errors.isEmpty {
                Text("No failures in the last \(range.title).")
                    .font(DS.font(13))
                    .foregroundColor(DS.Colors.textSecondary)
            } else {
                ForEach(errors, id: \.label) { error in
                    HStack {
                        Text(error.label).font(DS.font(13)).foregroundColor(DS.Colors.textPrimary)
                        Spacer()
                        Text("\(error.count)×, last \(error.last.formatted(.relative(presentation: .named)))")
                            .font(DS.font(12))
                            .foregroundColor(DS.Colors.textSecondary)
                    }
                }
                if let advice = advice(for: errors.first?.label) {
                    Text(advice).font(DS.font(11)).foregroundColor(DS.Colors.textTertiary)
                }
            }
        }
    }

    private func advice(for label: String?) -> String? {
        switch label {
        case "Key refused": return "Check your Thambi Cloud access token in the menu bar panel."
        case "Out of credit": return "The Thambi server has run out of credit. Try again later."
        case "Rate limited": return "Too many questions at once. Wait a minute and ask again."
        case "Offline", "Can't reach the service": return "Check the Wi-Fi connection."
        default: return nil
        }
    }

    // MARK: Library and storage

    private var librarySize: some View {
        AdminPanel(title: "Library") {
            let pages = addedMaterials.reduce(0) { $0 + $1.pageCount }
            let passages = library.materials.reduce(0) { $0 + $1.passageCount }
            let characters = library.materials.reduce(0) { $0 + $1.characterCount }
            let pictures = addedMaterials.reduce(0) { $0 + $1.pagesReadFromPictures }
            AdminRow(title: "Materials", value: "\(addedMaterials.count) in \(Set(addedMaterials.map(\.subject)).count) subjects")
            AdminRow(title: "Notes", value: "\(library.notes.count)")
            AdminRow(title: "Pages", value: "\(pages), \(pictures) read from pictures")
            AdminRow(title: "Passages searched", value: "\(passages)")
            // About four characters to a token in English.
            AdminRow(title: "Text kept", value: "\(ThambiUsage.compactCount(characters)) characters, about \(ThambiUsage.compactCount(characters / 4)) tokens")
        }
    }

    private var storageSizes: some View {
        AdminPanel(title: "On disk") {
            if let storage {
                AdminRow(title: "Library", value: StorageSizes.label(storage.library))
                AdminRow(title: "Notes", value: StorageSizes.label(storage.notes))
                AdminRow(title: "Usage counts", value: StorageSizes.label(storage.usage))
                AdminRow(title: "Everything else", value: StorageSizes.label(storage.other))
                AdminRow(title: "Total", value: StorageSizes.label(storage.total), isEmphasised: true)
            } else {
                Text("Measuring…").font(DS.font(13)).foregroundColor(DS.Colors.textTertiary)
            }
            Text("Original files are not counted: Thambi never copies them.")
                .font(DS.font(11))
                .foregroundColor(DS.Colors.textTertiary)
        }
    }

    // MARK: Clearing

    private var clearControls: some View {
        AdminPanel(title: "Clear data") {
            clearRow(title: "Usage counts", detail: "The numbers on this page. Answers keep working.", button: "Clear usage counts") { pendingClear = .usage }
            Divider().overlay(DS.Colors.borderSubtle)
            clearRow(title: "Ask conversation", detail: "The questions and answers on the Ask page.", button: "Clear conversation", isEnabled: !chat.messages.isEmpty) { pendingClear = .conversation }
            Divider().overlay(DS.Colors.borderSubtle)
            clearRow(title: "Library materials", detail: "The text Thambi kept from your files. Your original files, your notes and saved pictures stay.", button: "Remove all materials", isEnabled: !addedMaterials.isEmpty) { pendingClear = .materials }
        }
    }

    private func clearRow(title: String, detail: String, button: String, isEnabled: Bool = true, action: @escaping () -> Void) -> some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(DS.font(13, .medium)).foregroundColor(DS.Colors.textPrimary)
                Text(detail).font(DS.font(12)).foregroundColor(DS.Colors.textTertiary)
            }
            Spacer()
            WindowButton(title: button, isEnabled: isEnabled, action: action)
        }
    }

    private var clearTitle: String {
        switch pendingClear {
        case .usage: return "Clear the usage counts?"
        case .conversation: return "Clear the Ask conversation?"
        case .materials: return "Remove all \(addedMaterials.count) materials from your library?"
        case nil: return ""
        }
    }

    private var clearButtonTitle: String {
        switch pendingClear {
        case .usage: return "Clear usage counts"
        case .conversation: return "Clear conversation"
        case .materials: return "Remove all materials"
        case nil: return ""
        }
    }

    private var clearMessage: String {
        switch pendingClear {
        case .usage: return "The counts on this page are deleted. This can't be undone."
        case .conversation: return "The questions and answers on the Ask page are deleted."
        case .materials: return "Their text is deleted from Thambi. The original files stay where they are, and your notes and saved pictures are kept. Add the files again to bring them back."
        case nil: return ""
        }
    }

    private func performClear() {
        switch pendingClear {
        case .usage:
            ThambiUsageLog.clear()
            TimingStore.clear()
        case .conversation: chat.deleteConversation()
        case .materials: library.removeAllMaterials()
        case nil: break
        }
        pendingClear = nil
    }
}

// MARK: - Pieces

private struct AdminPanel<Content: View>: View {
    var title: String? = nil
    @ViewBuilder let content: () -> Content

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            if let title {
                Text(title)
                    .font(DS.font(12, .medium))
                    .foregroundColor(DS.Colors.textTertiary)
            }
            content()
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
    }
}

private struct AdminFact: View {
    let title: String
    let value: String
    let detail: String
    var isWarning = false

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title).font(DS.font(11, .medium)).foregroundColor(DS.Colors.textTertiary)
            Text(value)
                .font(DS.font(18, .semibold))
                .foregroundColor(isWarning ? DS.Colors.destructiveText : DS.Colors.textPrimary)
                .monospacedDigit()
                .lineLimit(1)
                .minimumScaleFactor(0.7)
            Text(detail).font(DS.font(11)).foregroundColor(DS.Colors.textSecondary).lineLimit(2)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .combine)
    }
}

private struct AdminRow: View {
    let title: String
    let value: String
    var isEmphasised = false

    var body: some View {
        HStack {
            Text(title).font(DS.font(13, isEmphasised ? .medium : .regular)).foregroundColor(DS.Colors.textPrimary)
            Spacer()
            Text(value).font(DS.font(12, isEmphasised ? .medium : .regular)).foregroundColor(DS.Colors.textSecondary).monospacedDigit()
        }
        .accessibilityElement(children: .combine)
    }
}

/// Space Thambi's own folder takes, measured off the main thread.
struct StorageSizes: Sendable {
    var library: Int64 = 0
    var notes: Int64 = 0
    var usage: Int64 = 0
    var other: Int64 = 0
    var total: Int64 { library + notes + usage + other }

    static func label(_ bytes: Int64) -> String {
        ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file)
    }

    static func measure() async -> StorageSizes {
        await Task.detached(priority: .utility) {
            let base = StudyLibraryStore.baseDirectory.resolvingSymlinksInPath().standardizedFileURL.path
            let library = StudyLibraryStore.libraryDirectory.resolvingSymlinksInPath().standardizedFileURL.path
            let notes = StudyLibraryStore.notesDirectory.resolvingSymlinksInPath().standardizedFileURL.path
            let usage = [ThambiUsageLog.fileURL, TimingStore.fileURL].map { $0.resolvingSymlinksInPath().standardizedFileURL.path }
            var sizes = StorageSizes()
            let keys: Set<URLResourceKey> = [.totalFileAllocatedSizeKey, .isRegularFileKey]
            guard let walker = FileManager.default.enumerator(at: URL(fileURLWithPath: base), includingPropertiesForKeys: Array(keys)) else { return sizes }
            var visited = 0
            while let url = walker.nextObject() as? URL, visited < 200_000 {
                visited += 1
                guard let values = try? url.resourceValues(forKeys: keys), values.isRegularFile == true else { continue }
                let bytes = Int64(values.totalFileAllocatedSize ?? 0)
                let path = url.resolvingSymlinksInPath().standardizedFileURL.path
                if usage.contains(path) { sizes.usage += bytes }
                else if StudyFileCheck.isPath(path, inside: library) { sizes.library += bytes }
                else if StudyFileCheck.isPath(path, inside: notes) { sizes.notes += bytes }
                else { sizes.other += bytes }
            }
            return sizes
        }.value
    }
}
