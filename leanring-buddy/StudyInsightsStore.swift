//
//  StudyInsightsStore.swift
//  leanring-buddy
//
//  Keeps answered questions on this Mac (a JSON file) for the weak-topic map and the mistake
//  notebook, and runs teach-back.
//

import Combine
import Foundation

@MainActor
final class StudyInsightsStore: ObservableObject {
    static let shared = StudyInsightsStore()

    struct TeachBackSession: Equatable {
        var topic: String
        var subject: String?
        var explanation = ""
        var review: TeachBackReview?
        var sources: [StudySource] = []
        var followUpAnswers: [Int: String] = [:]
        var followUpMarks: [Int: StudyAttempt.Verdict] = [:]
        var costRupees = 0.0
    }

    @Published private(set) var attempts: [StudyAttempt] = []
    @Published var teachBack: TeachBackSession?
    @Published private(set) var isWorking = false
    @Published var errorText: String?

    private let library: StudyLibraryStore
    private var isLoaded = false

    init(library: StudyLibraryStore = .shared) { self.library = library }

    nonisolated private static var file: URL {
        StudyLibraryStore.baseDirectory.appendingPathComponent("Practice", isDirectory: true).appendingPathComponent("attempts.json")
    }

    func loadIfNeeded() {
        guard !isLoaded else { return }
        isLoaded = true
        attempts = ThambiFiles.read([StudyAttempt].self, from: Self.file) ?? []
    }

    private func save() { ThambiFiles.write(attempts, to: Self.file) }

    // MARK: Recording

    func record(subject: String, question: String, expected: String, studentAnswer: String, verdict: StudyAttempt.Verdict, materialTitle: String?, sourceLabel: String?, wasSure: Bool = false) {
        loadIfNeeded()
        StudyPlanStore.shared.loadIfNeeded()
        let units = StudyPlanStore.shared.plan(for: subject)?.units ?? []
        let topic = StudyInsights.topic(of: question + " " + expected, units: units, fallback: materialTitle ?? subject)
        attempts.append(StudyAttempt(subject: subject, topic: topic, question: question, expected: expected, studentAnswer: studentAnswer,
                                     verdict: verdict, sourceLabel: sourceLabel, wasSure: wasSure))
        if attempts.count > StudyInsights.maximumAttempts { attempts.removeFirst(attempts.count - StudyInsights.maximumAttempts) }
        save()
    }

    func resolve(_ attemptID: UUID) {
        guard let attempt = attempts.first(where: { $0.id == attemptID }) else { return }
        // The same question missed twice is one entry in the notebook, so it goes together.
        for index in attempts.indices where attempts[index].subject == attempt.subject && attempts[index].question.caseInsensitiveCompare(attempt.question) == .orderedSame {
            attempts[index].isResolved = true
        }
        save()
    }

    func forget(subject: String) {
        attempts.removeAll { $0.subject == subject }
        save()
    }

    // MARK: Reading

    func mistakes(subject: String?) -> [StudyAttempt] { StudyInsights.mistakes(attempts, subject: subject) }

    func weakTopics(subject: String?, cards: [StudyCard]) -> [WeakTopic] {
        let titles = Dictionary(uniqueKeysWithValues: library.materials.map { ($0.id, $0.title) })
        var lapses: [String: (subject: String, topic: String, count: Int)] = [:]
        for card in cards where card.lapseCount > 0 {
            let units = StudyPlanStore.shared.plan(for: card.subject)?.units ?? []
            let topic = StudyInsights.topic(of: card.front + " " + card.back, units: units, fallback: card.materialID.flatMap { titles[$0] } ?? card.subject)
            lapses[card.subject + "|" + topic, default: (card.subject, topic, 0)].count += card.lapseCount
        }
        return StudyInsights.weakTopics(attempts, lapses: Array(lapses.values), now: Date(), subject: subject)
    }

    var lastPractised: [String: Date] {
        attempts.reduce(into: [:]) { $0[$1.subject] = max($0[$1.subject] ?? .distantPast, $1.at) }
    }

    // MARK: Teach-back

    func startTeachBack(topic: String, subject: String?) {
        errorText = nil
        teachBack = TeachBackSession(topic: topic, subject: subject)
    }

    func endTeachBack() { teachBack = nil; errorText = nil }

    /// One small AI call (about ₹0.03): the explanation and the passages about the topic.
    func reviewExplanation() {
        guard var session = teachBack, !isWorking else { return }
        let topic = session.topic.trimmingCharacters(in: .whitespacesAndNewlines)
        let explanation = session.explanation.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !topic.isEmpty, explanation.count >= 20 else {
            errorText = topic.isEmpty ? "Name the topic first." : "Write a little more, at least a sentence or two."
            return
        }
        isWorking = true
        errorText = nil
        Task {
            defer { isWorking = false }
            do {
                session.sources = await library.sources(for: topic, subject: session.subject, limit: 5).sources
                let reply = try await StudyAI.complete(
                    system: TeachBack.systemPrompt + StudyLanguage.current.instruction(answeringStudent: true),
                    document: session.sources.isEmpty ? nil : StudyPractice.sourcesBlock(session.sources),
                    prompt: TeachBack.prompt(topic: topic, explanation: explanation), maximumOutputTokens: 700)
                guard teachBack?.topic == session.topic else { return }
                guard let review = TeachBack.parse(reply.text) else {
                    errorText = "Thambi's reply couldn't be read. Try once more."
                    return
                }
                session.review = review
                session.costRupees += reply.rupees
                teachBack = session
                record(subject: session.sources.first?.subject ?? session.subject ?? "General", question: "Explain \(topic)",
                       expected: (review.missing + review.wrong).joined(separator: " "), studentAnswer: explanation,
                       verdict: review.verdict, materialTitle: session.sources.first?.materialTitle, sourceLabel: session.sources.first?.placeLabel)
                StudyProgressStore.shared.recordReview()
            } catch {
                errorText = StudyAI.friendlyError(error)
            }
        }
    }

    /// Follow-ups are marked by the student against the expected answer: free.
    func markFollowUp(_ index: Int, _ verdict: StudyAttempt.Verdict) {
        guard let session = teachBack, let review = session.review, review.followUps.indices.contains(index), session.followUpMarks[index] == nil else { return }
        teachBack?.followUpMarks[index] = verdict
        let followUp = review.followUps[index]
        let source = session.sources.first
        let subject = source?.subject ?? session.subject ?? "General"
        record(subject: subject, question: followUp.question, expected: followUp.answer, studentAnswer: session.followUpAnswers[index] ?? "",
               verdict: verdict, materialTitle: source?.materialTitle, sourceLabel: source?.placeLabel)
        if verdict != .correct {
            StudyPracticeStore.shared.addCard(StudyCard(front: followUp.question, back: followUp.answer, subject: subject,
                                                        materialID: source?.materialID, sourceLabel: source?.placeLabel, page: source?.page, origin: .quiz))
        }
    }
}
