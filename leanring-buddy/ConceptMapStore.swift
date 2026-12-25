//
//  ConceptMapStore.swift
//  leanring-buddy
//
//  Draws the concept map of a subject and keeps it (ConceptMaps in Thambi's data folder). Drawing it
//  is one question of the day; opening it again is free.
//

import Combine
import Foundation

@MainActor
final class ConceptMapStore: ObservableObject {

    static let shared = ConceptMapStore()

    /// The maps that are kept, by subject.
    @Published private(set) var maps: [String: SavedConceptMap] = [:]
    /// The subject whose map is being drawn. One at a time.
    @Published private(set) var subjectBeingDrawn: String?
    @Published var errorText: String?

    private let library = StudyLibraryStore.shared
    private var task: Task<Void, Never>?

    init() {
        let files = (try? FileManager.default.contentsOfDirectory(at: Self.folder, includingPropertiesForKeys: nil, options: .skipsHiddenFiles)) ?? []
        for file in files where file.pathExtension == "json" {
            guard let map = ThambiFiles.load(SavedConceptMap.self, from: file), ConceptMap.fileName(subject: map.subject) == file.lastPathComponent else { continue }
            maps[map.subject] = map
        }
    }

    nonisolated private static var folder: URL { StudyLibraryStore.baseDirectory.appendingPathComponent("ConceptMaps", isDirectory: true) }

    /// A map needs text to be drawn from.
    func canDraw(_ subject: String) -> Bool { library.materials.contains { $0.subject == subject && $0.passageCount > 0 } }

    /// Shows the kept map. Asks nothing.
    func open(_ subject: String) {
        errorText = nil
        guard let map = maps[subject], ConceptMap.drawing(of: map.source) != nil else {
            // Damaged: the menu offers to draw it again, and says that this is a question.
            maps[subject] = nil
            errorText = "The kept map of \(subject) can't be read any more. You can draw it again."
            return
        }
        show(map.source, isNew: false)
    }

    /// One question. The map that is kept already stays until the new one is there.
    func draw(_ subject: String) {
        guard subjectBeingDrawn == nil else { return }
        errorText = nil
        let sources = StudyPracticeStore.shared.practiceSources(subject: subject, materialID: nil, count: ConceptMap.passageCount)
        guard !sources.isEmpty else {
            errorText = "There is too little text in \(subject) to draw a map from. Add notes or a textbook first."
            return
        }
        subjectBeingDrawn = subject
        task = Task {
            defer { subjectBeingDrawn = nil }
            do {
                let reply = try await StudyAI.complete(
                    system: ConceptMap.systemPrompt + StudyLanguage.current.instruction(answeringStudent: false),
                    document: StudyPractice.sourcesBlock(sources),
                    prompt: ConceptMap.prompt(subject: subject), maximumOutputTokens: ConceptMap.maximumOutputTokens)
                guard !Task.isCancelled else { return }
                guard let read = ConceptMap.read(reply.text) else {
                    errorText = ConceptMap.unreadable
                    return
                }
                let map = SavedConceptMap(subject: subject, source: read.source, madeAt: Date())
                maps[subject] = map
                ThambiFiles.write(map, to: Self.folder.appendingPathComponent(ConceptMap.fileName(subject: subject)))
                show(read.source, isNew: true)
            } catch {
                if !Task.isCancelled { errorText = StudyAI.friendlyError(error) }
            }
        }
    }

    func stop() { task?.cancel() }

    /// In the panel Thambi's other drawings use, with "Save" and "Copy". A new map builds up part by part.
    private func show(_ source: String, isNew: Bool) {
        NotificationCenter.default.post(name: StudySocialStore.showDrawingNotification, object: nil, userInfo: ["source": source, "buildsUp": isNew])
    }
}
