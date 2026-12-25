//
//  RevisionView.swift
//  leanring-buddy
//
//  What the study window shows of revisions and concept maps: a bar below every page while one is
//  being made, read, or could not be made; the note with the part that is read marked; and the
//  entries in the menus of a file and a subject.
//

import SwiftUI

/// Making something goes on while another page is open, so the bar is below all of them.
struct StudyExtrasBar: View {
    @ObservedObject var library: StudyLibraryStore
    @Binding var page: MainWindowPage

    @ObservedObject private var revisions = RevisionStore.shared
    @ObservedObject private var maps = ConceptMapStore.shared

    /// The note that is read, as long as it exists.
    private var note: UUID? { library.notes.first { $0.id == revisions.playing?.noteID }?.id }

    var body: some View {
        VStack(spacing: 0) {
            if let text = maps.errorText { problem(text) { maps.errorText = nil } }
            if let text = revisions.errorText { problem(text) { revisions.errorText = nil } }
            if let subject = maps.subjectBeingDrawn { working("Drawing the concept map of \(subject)", stop: maps.stop) }
            if let title = revisions.titleBeingWritten { working("Writing a revision of \(title)", stop: revisions.stopWriting) }
            if let playing = revisions.playing { player(playing) }
        }
        .onChange(of: note) { _, note in
            // Started from the Library: the text comes with the voice. On another page it stays out of the way.
            if let note { if page == .library { show(note) } }
            // Deleted while it was read.
            else { revisions.stop() }
        }
        .onChange(of: maps.errorText) { _, text in announce(text) }
        .onChange(of: revisions.errorText) { _, text in announce(text) }
    }

    private func show(_ note: UUID) {
        library.noteToOpen = note
        page = .notes
    }

    private func announce(_ text: String?) {
        if let text { AccessibilityNotification.Announcement(text).post() }
    }

    private func problem(_ text: String, close: @escaping () -> Void) -> some View {
        bar {
            Text(text).font(DS.Text.body).foregroundColor(DS.Colors.textPrimary).fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
            WindowButton(title: "Close", prominence: .plain, action: close)
        }
    }

    private func working(_ text: String, stop: @escaping () -> Void) -> some View {
        bar {
            ProgressView().controlSize(.small)
            Text(text).font(DS.Text.body).foregroundColor(DS.Colors.cool).lineLimit(1)
            Spacer(minLength: 0)
            WindowButton(title: "Stop", prominence: .plain, action: stop)
        }
    }

    private func player(_ playing: RevisionStore.Playing) -> some View {
        bar {
            VStack(alignment: .leading, spacing: 1) {
                Text(playing.title).font(DS.Text.body).foregroundColor(DS.Colors.textPrimary).lineLimit(1)
                Text(playing.reading.label).font(DS.Text.callout).foregroundColor(DS.Colors.textTertiary)
            }
            Spacer(minLength: 0)
            if page != .notes, let note { WindowButton(title: "Show the text", prominence: .plain) { show(note) } }
            WindowButton(title: "Back one part", prominence: .plain, action: revisions.back)
            WindowButton(title: playing.reading.isPaused ? "Go on" : "Pause", action: playing.reading.isPaused ? revisions.goOn : revisions.pause)
            WindowButton(title: "Next part", prominence: .plain, isEnabled: !playing.reading.isAtLastPart, action: revisions.next)
            WindowButton(title: "Stop", prominence: .plain, action: revisions.stop)
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Reading \(playing.title)")
    }

    private func bar(@ViewBuilder _ content: () -> some View) -> some View {
        let shape = RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous)
        return HStack(spacing: 10, content: content)
            .padding(.horizontal, 14)
            .padding(.vertical, 8)
            .frame(maxWidth: .infinity)
            .background(shape.fill(DS.Colors.background))
            .overlay(shape.strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
            .padding([.trailing, .bottom], DS.Layout.sheetInset)
    }
}

/// A revision while it is read, in the place of the note's editor: the part the voice is in is
/// marked, and the page follows it.
struct RevisionText: View {
    let reading: RevisionReading
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        ScrollViewReader { scroll in
            ScrollView {
                VStack(alignment: .leading, spacing: 4) {
                    ForEach(Array(reading.parts.enumerated()), id: \.offset) { index, part in
                        let isRead = index == reading.part
                        Text(part.text)
                            .font(DS.font(14))
                            .foregroundColor(isRead ? DS.Colors.textPrimary : DS.Colors.textSecondary)
                            .lineSpacing(3)
                            .textSelection(.enabled)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .padding(10)
                            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(isRead ? DS.Colors.coolSubtle : Color.clear))
                            .accessibilityAddTraits(isRead ? .isSelected : [])
                            .id(index)
                    }
                }
                .frame(maxWidth: DS.Layout.readableWidth, alignment: .leading)
                .padding(12)
                .frame(maxWidth: .infinity, alignment: .topLeading)
            }
            .onChange(of: reading.part, initial: true) { _, part in
                if reduceMotion { scroll.scrollTo(part, anchor: .center) }
                else { withAnimation(DS.Motion.inOut()) { scroll.scrollTo(part, anchor: .center) } }
            }
        }
    }
}

/// The concept map in the menu of a subject. Drawing one is a question and says so; opening it is free.
struct ConceptMapMenu: View {
    let subject: String
    @ObservedObject private var maps = ConceptMapStore.shared

    var body: some View {
        if maps.maps[subject] != nil {
            Button("Open concept map") { maps.open(subject) }
            if maps.canDraw(subject) { Button("Draw it again (uses one question)") { maps.draw(subject) }.disabled(maps.subjectBeingDrawn != nil) }
        } else if maps.canDraw(subject) {
            Button("Draw a concept map (uses one question)") { maps.draw(subject) }.disabled(maps.subjectBeingDrawn != nil)
        }
    }
}

/// The same beside the name of the subject on the Library page.
struct ConceptMapButton: View {
    let subject: String
    @ObservedObject private var maps = ConceptMapStore.shared

    var body: some View {
        if maps.maps[subject] != nil || maps.canDraw(subject) {
            Menu { ConceptMapMenu(subject: subject) } label: { Text("Concept map").font(DS.font(13, .medium)) }
                .menuStyle(.borderlessButton)
                .fixedSize()
        }
    }
}

/// The revision in the menu of a file.
struct RevisionMenu: View {
    let material: StudyMaterial
    @ObservedObject private var revisions = RevisionStore.shared

    var body: some View {
        if let note = revisions.note(for: material) {
            Button("Listen to a revision") { revisions.read(note) }
            Button("Make a new one (uses one question)") { revisions.write(material) }.disabled(revisions.titleBeingWritten != nil)
        } else if material.passageCount > 0 {
            Button("Listen to a revision (uses one question)") { revisions.write(material) }.disabled(revisions.titleBeingWritten != nil)
        }
    }
}
