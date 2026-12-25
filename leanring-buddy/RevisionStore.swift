//
//  RevisionStore.swift
//  leanring-buddy
//
//  Has a revision written, keeps it as a note, and reads it aloud (StudyRevision.swift has the
//  rules). Writing one is one question of the day; reading it again is free and stays on this Mac.
//
//  A revision may be made in every study mode, Restricted too: it only retells the student's own
//  material, and is kept as a note because the student pressed the button for it.
//

import Combine
import Foundation

@MainActor
final class RevisionStore: ObservableObject {

    static let shared = RevisionStore()

    struct Playing: Equatable {
        var title: String
        var noteID: UUID
        var reading: RevisionReading
    }

    /// The revision the voice is reading, or paused in. Nil when it ended or was stopped.
    @Published private(set) var playing: Playing?
    /// The file a revision is being written of. One at a time.
    @Published private(set) var titleBeingWritten: String?
    @Published var errorText: String?

    /// Ends an answer that is being spoken: there is one voice at a time.
    var beforeReading: () -> Void = {}
    /// The student is asking something, or an answer is spoken. Then a revision that is ready waits.
    var isBusy: () -> Bool = { false }
    /// The controls are in the study window. Without it nothing is read: a revision that is still being
    /// written then becomes a note, and that is all.
    var isWindowOpen = false { didSet { if !isWindowOpen { stop() } } }

    private let library = StudyLibraryStore.shared
    private lazy var voice = SystemSpeechTTSClient()
    private var saved: [SavedRevision]
    private var writing: Task<Void, Never>?
    private var speaking: Task<Void, Never>?

    init() { saved = ThambiFiles.load([SavedRevision].self, from: Self.file) ?? [] }

    nonisolated private static var file: URL {
        StudyLibraryStore.baseDirectory.appendingPathComponent("Revisions", isDirectory: true).appendingPathComponent("revisions.json")
    }

    /// The note with the revision of a file, if there is one and the file has not changed since.
    func note(for material: StudyMaterial) -> StudyMaterial? {
        guard let revision = saved.first(where: { $0.materialID == material.id }),
              revision.isCurrent(pages: material.pageCount, passages: material.passageCount, characters: material.characterCount) else { return nil }
        return library.notes.first { $0.id == revision.noteID }
            ?? library.notes.first { URL(fileURLWithPath: $0.sourcePath).lastPathComponent == revision.noteFile }
    }

    // MARK: Writing

    /// One question. A revision that is there already stays a note of its own.
    func write(_ material: StudyMaterial) {
        guard titleBeingWritten == nil else { return }
        errorText = nil
        let sources = StudyPracticeStore.shared.practiceSources(subject: nil, materialID: material.id, count: StudyRevision.passageCount)
        guard !sources.isEmpty else {
            errorText = "There is too little text in \(material.title) for a revision."
            return
        }
        titleBeingWritten = material.title
        writing = Task {
            defer { titleBeingWritten = nil }
            do {
                let reply = try await StudyAI.complete(system: StudyRevision.instructions, document: StudyPractice.sourcesBlock(sources),
                                                       prompt: StudyRevision.prompt(title: material.title), maximumOutputTokens: StudyRevision.maximumOutputTokens)
                guard !Task.isCancelled else { return }
                guard let script = StudyRevision.script(from: reply.text) else {
                    errorText = StudyRevision.unreadable
                    return
                }
                let title = StudyRevision.noteTitle(for: material.title)
                guard let file = library.saveNote(title: title, markdown: "# \(title)\n\n\(script)\n"),
                      let note = library.notes.first(where: { $0.sourcePath == file.path }) else {
                    errorText = "The revision couldn't be saved. Check that the disk isn't full."
                    return
                }
                let revision = SavedRevision(materialID: material.id, noteID: note.id, noteFile: file.lastPathComponent, pages: material.pageCount,
                                             passages: material.passageCount, characters: material.characterCount, madeAt: Date())
                saved = SavedRevision.list(saved, adding: revision, notes: Set(library.notes.map(\.id)))
                ThambiFiles.write(saved, to: Self.file)
                if isWindowOpen { read(note, waits: isBusy()) }
            } catch {
                if !Task.isCancelled { errorText = StudyAI.friendlyError(error) }
            }
        }
    }

    func stopWriting() { writing?.cancel() }

    // MARK: Reading

    func read(_ note: StudyMaterial, waits: Bool = false) {
        errorText = nil
        stop()
        guard mayRead() else { return }
        let text = library.noteText(for: note)
        guard var reading = RevisionReading(parts: StudyRevision.parts(of: text)) else {
            errorText = "There is nothing to read in this note."
            return
        }
        if waits { reading.pause() }
        playing = Playing(title: StudyRevision.title(of: text) ?? note.title, noteID: note.id, reading: reading)
        if !waits { speak() }
    }

    private func mayRead() -> Bool {
        let lecture = LectureRecorder.shared.phase
        guard lecture == .recording || lecture == .finishing else { return true }
        errorText = "A lecture is being recorded, and the voice would be in it. Listen when that is done."
        return false
    }

    private func speak() {
        guard let reading = playing?.reading else { return }
        beforeReading()
        // At once, or the old voice could still end the reading before the new one begins.
        silence()
        let segments = reading.left.map { place in
            SpokenSegment(text: place.text) { [weak self] in self?.playing?.reading.reached(part: place.part, sentence: place.sentence) }
        }
        speaking = Task { [voice] in
            // Throws only when it was stopped before the first word.
            try? await voice.speakSegments(segments) { self.playing = nil }
        }
    }

    private func silence() {
        speaking?.cancel()
        speaking = nil
        voice.stopPlayback()
    }

    /// Also when the student begins to talk, an answer comes or a lecture is recorded.
    func pause() {
        guard let reading = playing?.reading, !reading.isPaused else { return }
        playing?.reading.pause()
        silence()
    }

    func goOn() {
        errorText = nil
        guard playing?.reading.isPaused == true, mayRead() else { return }
        playing?.reading.goOn()
        speak()
    }

    func next() { move { $0.next() } }
    func back() { move { $0.back() } }

    private func move(_ change: (inout RevisionReading) -> Void) {
        guard var reading = playing?.reading else { return }
        change(&reading)
        playing?.reading = reading
        if !reading.isPaused { speak() }
    }

    func stop() {
        // The voice engine is shared: a paused revision must not cut an answer short.
        if let playing, !playing.reading.isPaused { silence() }
        playing = nil
    }
}
