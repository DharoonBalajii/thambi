//
//  LectureView.swift
//  leanring-buddy
//
//  Lecture to notes: record the class or open a recording, watch it being written down, then make
//  notes from it. Shown on the Notes page.
//

import SwiftUI
import UniformTypeIdentifiers

struct LectureView: View {
    @ObservedObject var recorder: LectureRecorder
    @ObservedObject var library: StudyLibraryStore
    let onSaved: () -> Void

    @State private var confirmsDiscard = false

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            controls
            if let error = recorder.errorText {
                Text(error).font(DS.font(13)).foregroundColor(DS.Colors.destructiveText).fixedSize(horizontal: false, vertical: true)
            }
            if recorder.isEmpty && !recorder.isBusy { explanation } else { content }
        }
        .padding(.horizontal, 28).padding(.bottom, 24)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .onAppear { recorder.loadDraftIfNeeded() }
        .confirmationDialog("Discard this lecture?", isPresented: $confirmsDiscard, titleVisibility: .visible) {
            Button("Discard", role: .destructive) { recorder.discard() }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("The transcript and notes that aren't saved are deleted.")
        }
    }

    // MARK: Controls

    @ViewBuilder
    private var controls: some View {
        HStack(spacing: 10) {
            switch recorder.phase {
            case .recording:
                Image(systemName: "record.circle").foregroundColor(DS.Colors.destructive).accessibilityHidden(true)
                Text(LectureText.clock(recorder.elapsed)).font(.system(size: 15, weight: .medium, design: .monospaced)).foregroundColor(DS.Colors.textPrimary)
                    .accessibilityLabel("Recording, \(LectureText.clock(recorder.elapsed))")
                WindowButton(title: "Stop", systemImage: "stop.fill", prominence: .primary) { recorder.stop() }
            case .readingFile:
                ProgressView().controlSize(.small)
                Text("Written down to \(LectureText.clock(recorder.elapsed))").font(DS.font(13)).foregroundColor(DS.Colors.textSecondary)
                WindowButton(title: "Stop") { recorder.stop() }
            case .finishing:
                ProgressView().controlSize(.small)
                Text("One moment").font(DS.font(13)).foregroundColor(DS.Colors.textSecondary)
            case .idle:
                if recorder.isEmpty {
                    WindowButton(title: "Record a lecture", systemImage: "mic", prominence: .primary) { recorder.startRecording() }
                    WindowButton(title: "Open a recording", systemImage: "waveform", action: openRecording)
                    if LectureRecorder.languages.count > 1 {
                        Picker("Language", selection: $recorder.localeIdentifier) {
                            ForEach(LectureRecorder.languages, id: \.self) { Text(AppleSpeechTranscriptionProvider.dictationLanguageName(for: $0)).tag($0) }
                        }
                        .labelsHidden().frame(width: 180).accessibilityLabel("Lecture language")
                    }
                } else {
                    TextField("Lecture title", text: $recorder.title)
                        .textFieldStyle(.plain).font(DS.font(16, .semibold)).foregroundColor(DS.Colors.textPrimary)
                    Spacer()
                    if recorder.notes == nil {
                        WindowButton(title: recorder.isMakingNotes ? "Making notes" : "Make notes, about \(StudyCost.label(rupees: LectureText.estimatedRupees(recorder.segments)))",
                                     systemImage: "sparkles", isEnabled: !recorder.isMakingNotes && !recorder.segments.isEmpty) { recorder.makeNotes() }
                    }
                    WindowButton(title: recorder.notes == nil ? "Save transcript" : "Save notes", prominence: .primary, isEnabled: !recorder.isMakingNotes) {
                        if recorder.save(to: library) { onSaved() }
                    }
                    WindowButton(title: "Discard", isEnabled: !recorder.isMakingNotes) { confirmsDiscard = true }
                }
            }
            if recorder.isBusy { Spacer() }
        }
    }

    private func openRecording() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.audio, .movie]
        panel.prompt = "Write it down"
        panel.message = "Choose a recording of a lecture. It is read on this Mac and not copied."
        if panel.runModal() == .OK, let url = panel.url { recorder.read(url) }
    }

    private var explanation: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Thambi writes down what is said, on this Mac. The sound is never kept or sent anywhere.")
            Text("Afterwards you can make notes from it. Only then does the text go to the AI, and you see the cost first.")
            Text("Ask your teacher before recording a class.")
        }
        .font(DS.font(14)).foregroundColor(DS.Colors.textSecondary).frame(maxWidth: 520, alignment: .leading)
    }

    // MARK: Content

    private var content: some View {
        ScrollViewReader { proxy in
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    if let notes = recorder.notes {
                        ForEach(Array(NotesMarkdown.lines(from: notes).enumerated()), id: \.offset) { _, line in NotesLineView(line: line) }
                        HStack {
                            Text("Transcript").font(DS.font(13, .semibold)).foregroundColor(DS.Colors.textPrimary)
                            Spacer()
                            if recorder.costRupees > 0 { Text(StudyCost.label(rupees: recorder.costRupees)).font(.system(size: 11, design: .monospaced)).foregroundColor(DS.Colors.textTertiary) }
                        }
                        .padding(.top, 10)
                    }
                    ForEach(Array(recorder.segments.enumerated()), id: \.offset) { _, segment in
                        row(clock: segment.start, text: segment.text, color: DS.Colors.textPrimary)
                    }
                    if !recorder.partial.isEmpty { row(clock: nil, text: recorder.partial, color: DS.Colors.textTertiary) }
                    Color.clear.frame(height: 1).id("end")
                }
                .frame(maxWidth: 760, alignment: .leading)
            }
            .onChange(of: recorder.segments.count) { if recorder.isBusy { proxy.scrollTo("end", anchor: .bottom) } }
            .onChange(of: recorder.partial) { if recorder.isBusy { proxy.scrollTo("end", anchor: .bottom) } }
        }
    }

    private func row(clock: Double?, text: String, color: Color) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 14) {
            Text(clock.map(LectureText.clock) ?? "now").font(.system(size: 12, design: .monospaced)).foregroundColor(DS.Colors.textTertiary).frame(width: 56, alignment: .trailing)
            Text(text).font(DS.font(14)).foregroundColor(color).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
        }
    }
}
