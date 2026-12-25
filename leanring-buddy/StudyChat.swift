//
//  StudyChat.swift
//  leanring-buddy
//
//  The Ask page of the Thambi window: typed questions answered in writing from your own
//  materials, with numbered sources you can open.
//
//  • Finding the passages is free and happens on this Mac. The question and those few passages
//    (about ₹0.01 of reading) go to the AI service; nothing else in the library is sent.
//  • No screenshot is taken here, which keeps a written question at about ₹0.03.
//  • Conversations are kept on this Mac (StudyConversations.swift) unless the student turns that
//    off. Nothing is kept by the AI service on Thambi's behalf.
//

import Combine
import Foundation

nonisolated struct StudyChatMessage: Identifiable, Equatable, Sendable {
    enum Role: Sendable { case student, thambi }
    let id = UUID()
    var role: Role
    var text: String
    var sources: [StudySource] = []
    var citedNumbers: [Int] = []
    var isStreaming = false
    var errorText: String?
    /// It reached the most it may write and stops in the middle.
    var wasCutOff = false
    var savedNotePath: String?
    var modeUsed: StudyMode = .write
    var subjectScope: String?
    var format: StudyAnswerFormat = .normal
    /// What this answer cost, from its token counts.
    var costRupees: Double?
    /// The model on this Mac that wrote it; nil when it came from the cloud.
    var localModel: String?
    /// With an answer that may be shown again when the same question is asked (EarlierAnswer.swift).
    var askedWith: EarlierAnswer.AskedWith?
    /// Shown again from an earlier conversation: when it was written.
    var writtenAt: Date?
    /// A sum that was worked out on this Mac.
    var isSum = false

    /// The quiet line under an answer that no AI was asked for.
    var hereLine: String? { isSum ? "Worked out on this Mac." : writtenAt.map { EarlierAnswer.line(for: $0) } }
}

@MainActor
final class StudyChatModel: ObservableObject {

    @Published private(set) var messages: [StudyChatMessage] = []
    @Published private(set) var isAnswering = false
    /// Nil means every subject.
    @Published var subjectScope: String?
    @Published private(set) var mode: StudyMode = ThambiSettings.studyMode
    /// Marks the next answers are written for. "for 5 marks" in a question wins over this.
    @Published var answerFormat: StudyAnswerFormat = .normal
    /// Put in the question box when Ask opens (the guided start).
    var suggestedQuestion: String?
    /// What is typed in the question box and not sent, so that it is there again when the page or the
    /// window was closed.
    var draft = ""
    /// The language answers are written in, shared with quizzes and cards.
    @Published var answerLanguage: StudyLanguage = .current { didSet { StudyLanguage.current = answerLanguage } }
    /// Token counts of the last answer (counts only), for the log and cost checks.
    private(set) var lastTokenSummary = ""

    private let library: StudyLibraryStore
    private let claudeAPI = ClaudeAPI(model: ThambiModelRouter.haikuModelID, purpose: .typed)
    private let conversations = StudyConversationStore.shared
    /// The conversation on screen; a new one gets a new file.
    @Published private(set) var conversationID = UUID()
    private var conversationStartedAt = Date()
    private var answerTask: Task<Void, Never>?
    private var currentAnswerID: UUID?
    private var modeObserver: NSObjectProtocol?

    #if DEBUG
    /// A made-up conversation for pictures of the Ask page. No AI is called.
    func setMessagesForTesting(_ newMessages: [StudyChatMessage]) { messages = newMessages }
    #endif

    init(library: StudyLibraryStore = .shared) {
        self.library = library
        modeObserver = NotificationCenter.default.addObserver(forName: ThambiSettings.studyModeChangedNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.mode = ThambiSettings.studyMode }
        }
    }

    func setMode(_ newMode: StudyMode) {
        ThambiSettings.studyMode = newMode
    }

    static let systemPrompt = """
    you're thambi, a study buddy for college students. the student typed a question in the thambi app and will read your answer on screen.

    rules:
    - answer like a good senior explaining before an exam: clear, correct, no filler. start with the direct answer, then the why.
    - use markdown: short paragraphs, bullet points for steps or lists, **bold** for key terms, `code` for code. headings only for long answers. no tables wider than four columns.
    - keep it as short as the question allows. a definition is two or three sentences; "explain in detail" or "make notes" can be long.
    - if they ask for exam help, show how marks are usually earned: definition, diagram in words if needed, example, key points.
    - write formulas in latex: $...$ inside a line, and $$...$$ on a line of its own for a formula worth setting out. plain words need none.
    - never invent page numbers, sources or quotes.
    - if something is ambiguous, answer the most likely meaning and say what you assumed.
    """

    /// - Parameter asksTheAI: The student pressed "Again" or "Ask again".
    func ask(_ rawQuestion: String, asksTheAI: Bool = false) {
        let question = rawQuestion.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !question.isEmpty, !isAnswering else { return }
        if !asksTheAI, answerHere(question) { return }
        let askedWith = messages.isEmpty ? askedWithNow() : nil
        let modeForThisQuestion = mode
        let scope = subjectScope
        // "Go on" sends the end of the last answer, so the next one can continue from there. The
        // rest of a long answer gets as much room as its beginning had.
        let goesOn = GoOn.isAsked(question)
        let format = StudyAnswerFormat.detected(in: question) ?? (goesOn ? messages.last?.format : nil) ?? answerFormat
        messages.append(StudyChatMessage(role: .student, text: question, modeUsed: modeForThisQuestion, subjectScope: scope))
        let answer = StudyChatMessage(role: .thambi, text: "", isStreaming: true, modeUsed: modeForThisQuestion, subjectScope: scope, format: format)
        messages.append(answer)
        let answerID = answer.id
        isAnswering = true
        currentAnswerID = answerID
        let askedIn = conversationID
        StudyGuide.didAsk = true

        // Earlier turns ride along (shortened) so follow-ups like "give an example" work.
        let earlier = messages.dropLast(2)
        let history = earlier.pairsForHistory(keepsTheEndOfTheLast: goesOn)

        answerTask = Task { [weak self] in
            guard let self else { return }
            // A stopped answer finishing late must not mark a newer one as done.
            defer {
                if self.currentAnswerID == answerID { self.isAnswering = false }
                // An earlier conversation that was opened meanwhile was not asked anything.
                if self.conversationID == askedIn { self.keepConversation() }
            }
            // "Go on" is about the same passages as the question before it.
            var searchText = GoOn.searchQuestion(question, earlier: earlier.filter { $0.role == .student }.map(\.text))
            // English notes can't be searched with Tamil or Hindi words, so those become English
            // search words first (one tiny call, well under a paisa). If that fails, search as typed.
            let place = AnswerEngine.current.place(isOnline: ThambiNetwork.shared.isOnline, hasLocalModel: true)
            if place == .cloud, StudyLanguage.isMostlyIndianScript(searchText), !library.materials.isEmpty,
               let translated = try? await StudyAI.complete(system: StudyLanguage.searchTranslationPrompt, document: nil, prompt: searchText, maximumOutputTokens: 60),
               !translated.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                searchText += " " + translated.text
            }
            guard !Task.isCancelled else { return }
            let found = await library.sources(for: searchText, subject: scope, dropsWeakOnes: !modeForThisQuestion.usesOnlyMaterials)
            self.update(answerID) { $0.sources = found.sources }

            guard let place else {
                self.update(answerID) { $0.isStreaming = false; $0.errorText = "You're offline. Thambi needs the internet to answer." }
                return
            }
            if place == .thisMac {
                await self.answerOnThisMac(answerID, question: question, format: format, mode: modeForThisQuestion, found: found.sources, history: earlier.pairsForHistory())
                return
            }
            let modelDecision = ThambiModelRouter.serverChosen
            claudeAPI.model = modelDecision.modelID
            let writeRule = modeForThisQuestion.mayWrite
                ? ""
                : "\n- the student's study mode does not let you write for them: don't produce essays, full assignment answers or code to submit. explain and guide instead."
            // What differs between students stays out of the instructions everyone shares.
            let personal = StudyLanguage.current.instruction(answeringStudent: true) + writeRule + ThambiMemory.promptSection(for: ThambiMemory.load())
            // A subject kept in memory rides along whole, in its own block cached for an hour. The
            // passages are then only needed to cite pages, so three are enough.
            let memorySubject = library.memorySubject(scope: scope, sources: found.sources)
            let subjectMemory = library.subjectMemory(for: memorySubject)
            let sources = subjectMemory == nil ? found.sources : Array(found.sources.prefix(3))
            if sources.count != found.sources.count { self.update(answerID) { $0.sources = sources } }
            let sourcesSection = library.materials.isEmpty && !modeForThisQuestion.usesOnlyMaterials
                ? nil
                : StudyLibrary.promptSection(sources: sources, mode: modeForThisQuestion, isSpoken: false)

            do {
                let (fullText, _, wasCutOff) = try await claudeAPI.analyzeImageStreaming(
                    images: [],
                    systemPrompt: Self.systemPrompt,
                    personalInstructions: personal,
                    subjectMemoryText: subjectMemory?.text,
                    passagesText: sourcesSection,
                    maximumOutputTokens: format.maximumOutputTokens,
                    conversationHistory: history,
                    // The rest of an answer is not a second full answer of the chosen length.
                    userPrompt: (goesOn ? nil : format.instruction).map { "\(question)\n\n(\($0))" } ?? question,
                    onTextChunk: { [weak self] partial in
                        self?.showPartial(partial, of: answerID)
                    }
                )
                let cleaned = StudyLibrary.withoutUnknownCitations(SpeechTimedTags.withoutLeakedReasoning(fullText), sourceCount: sources.count)
                let cited = StudyLibrary.citedSourceNumbers(in: cleaned, sourceCount: sources.count)
                let usage = claudeAPI.lastTokenUsage
                update(answerID) {
                    $0.text = cleaned
                    $0.citedNumbers = cited
                    $0.isStreaming = false
                    $0.wasCutOff = wasCutOff
                    $0.costRupees = usage.rupees
                    $0.askedWith = cleaned.isEmpty || wasCutOff ? nil : askedWith
                }
                lastTokenSummary = claudeAPI.lastTokenUsage.summary
                print("📚 Ask: \(sources.count) sources, cited \(cited.count)\(memorySubject == nil ? "" : ", subject kept in memory") — tokens \(claudeAPI.lastTokenUsage.summary)")
                // Write mode and the student asked for notes: keep them without another click.
                if modeForThisQuestion.mayWrite, NotesMarkdown.userAskedToWrite(question) {
                    saveAsNote(answerID)
                }
            } catch is CancellationError {
                update(answerID) { $0.isStreaming = false }
            } catch {
                let isCancelled = (error as NSError).code == NSURLErrorCancelled
                // The cloud can't be reached: this Mac answers instead, when it can.
                if !isCancelled, AnswerEngine.current == .automatic, (error as NSError).domain == NSURLErrorDomain || (error as NSError).code == 401,
                   messages.first(where: { $0.id == answerID })?.text.isEmpty == true, await LocalAnswers.shared.refresh() != nil {
                    await answerOnThisMac(answerID, question: question, format: format, mode: modeForThisQuestion, found: found.sources, history: earlier.pairsForHistory())
                    return
                }
                print("📚 Ask failed: \((error as NSError).code)")
                update(answerID) {
                    $0.isStreaming = false
                    if !isCancelled {
                        $0.errorText = ThambiCloud.errorText(code: (error as NSError).code, detail: error.localizedDescription, isCloud: ThambiCloud.isEnabled)
                    }
                }
            }
        }
    }

    /// A sum, or a question with an answer from before: shown at once and nothing is sent. False when the
    /// AI has to answer. Commands are for the voice and the menu bar panel: here "open" may be a question.
    private func answerHere(_ question: String) -> Bool {
        guard ThambiPrivacy.hasAcceptedCurrentVersion else { return false }
        var answer = StudyChatMessage(role: .thambi, text: "", modeUsed: mode, subjectScope: subjectScope)
        // Restricted promises answers from the materials only.
        if !mode.usesOnlyMaterials, let sum = LocalSum.parse(question) {
            answer.text = sum.page
            answer.isSum = true
        } else if messages.isEmpty, let earlier = EarlierAnswer.find(question, subject: subjectScope, format: StudyAnswerFormat.detected(in: question) ?? answerFormat,
                                                                     asked: askedWithNow(), in: conversations.conversations) {
            answer.text = earlier.text
            answer.sources = earlier.sources
            answer.citedNumbers = earlier.citedNumbers
            answer.format = earlier.format ?? .normal
            answer.savedNotePath = earlier.savedNotePath.flatMap { FileManager.default.fileExists(atPath: $0) ? $0 : nil }
            answer.writtenAt = earlier.askedWith?.at
        } else {
            return false
        }
        messages += [StudyChatMessage(role: .student, text: question, modeUsed: mode, subjectScope: subjectScope), answer]
        keepConversation()
        print("⚡️ Ask: answered here, nothing was sent")
        return true
    }

    private func askedWithNow() -> EarlierAnswer.AskedWith {
        let materials = library.materials.filter { subjectScope == nil || $0.subject == subjectScope }
        return .init(at: Date(), mode: mode.rawValue, language: answerLanguage.rawValue, materials: EarlierAnswer.fingerprint(materials.map { ($0.id, $0.passageCount) }))
    }

    /// The same question answered by a model on this Mac: free, private and slower, with fewer
    /// passages because a small model holds less.
    private func answerOnThisMac(_ answerID: UUID, question: String, format: StudyAnswerFormat, mode: StudyMode, found: [StudySource],
                                 history: [(userPlaceholder: String, assistantResponse: String)]) async {
        let local = LocalAnswers.shared
        guard let model = await local.refresh() else {
            update(answerID) {
                $0.isStreaming = false
                $0.errorText = (ThambiNetwork.shared.isOnline ? "" : "You're offline. ") + (LocalAnswers.LocalError.none.errorDescription ?? "")
            }
            return
        }
        let sources = LocalAnswerRules.fitting(found, characters: local.sourceCharacters)
        update(answerID) { $0.sources = sources; $0.localModel = model.name }
        let section = library.materials.isEmpty && !mode.usesOnlyMaterials ? nil : StudyLibrary.promptSection(sources: sources, mode: mode, isSpoken: false)
        let writeRule = mode.mayWrite ? "" : "\nExplain and guide. Do not write essays, full assignment answers or code to submit."
        do {
            let text = try await local.answer(
                system: LocalAnswerRules.systemPrompt + StudyLanguage.current.instruction(answeringStudent: true) + writeRule, history: history, document: section,
                prompt: "Question: \(question)" + (format.instruction.map { "\n(\($0))" } ?? ""), maximumOutputTokens: format.maximumOutputTokens
            ) { [weak self] partial in self?.showPartial(partial, of: answerID) }
            guard !Task.isCancelled else { return }
            let cleaned = StudyLibrary.withoutUnknownCitations(text, sourceCount: sources.count)
            update(answerID) {
                $0.text = cleaned
                $0.citedNumbers = StudyLibrary.citedSourceNumbers(in: cleaned, sourceCount: sources.count)
                $0.isStreaming = false
                if cleaned.isEmpty { $0.errorText = "The model on this Mac gave no answer. Try asking it differently." }
            }
            print("📚 Ask: answered on this Mac")
            if mode.mayWrite, NotesMarkdown.userAskedToWrite(question) { saveAsNote(answerID) }
        } catch is CancellationError {
            update(answerID) { $0.isStreaming = false }
        } catch {
            let isCancelled = (error as NSError).code == NSURLErrorCancelled
            update(answerID) {
                $0.isStreaming = false
                if !isCancelled { $0.errorText = error.localizedDescription }
            }
        }
    }

    func stop() {
        showWhatWaits()
        answerTask?.cancel()
        answerTask = nil
        currentAnswerID = nil
        isAnswering = false
        if let index = messages.lastIndex(where: { $0.isStreaming }) { messages[index].isStreaming = false }
    }

    func clear() {
        stop()
        messages.removeAll()
        conversationID = UUID()
        conversationStartedAt = Date()
    }

    /// "Clear conversation" on the Usage page: from the screen, and from the list of earlier ones.
    func deleteConversation() {
        let id = conversationID
        clear()
        conversations.delete(id)
    }

    // MARK: Kept conversations

    private func keepConversation() {
        let kept = messages.filter { !$0.isStreaming && $0.errorText == nil && !$0.text.isEmpty }
        // A question that failed on its own isn't worth keeping, nor are sums, nor an answer that is
        // in the list already.
        guard kept.contains(where: { $0.role == .thambi && $0.hereLine == nil }) else { return }
        conversations.save(SavedConversation(
            id: conversationID, subject: kept.last(where: { $0.role == .student })?.subjectScope, createdAt: conversationStartedAt, updatedAt: Date(),
            messages: kept.map {
                SavedConversation.Message(isStudent: $0.role == .student, text: $0.text, sources: $0.sources, citedNumbers: $0.citedNumbers,
                                          subject: $0.subjectScope, format: $0.format, costRupees: $0.costRupees, savedNotePath: $0.savedNotePath, localModel: $0.localModel,
                                          askedWith: $0.askedWith, writtenAt: $0.writtenAt, isSum: $0.isSum ? true : nil)
            }))
    }

    /// Puts an earlier conversation back on screen; the next question carries on from it.
    func open(_ conversation: SavedConversation) {
        guard conversation.id != conversationID || messages.isEmpty else { return }
        stop()
        conversationID = conversation.id
        conversationStartedAt = conversation.createdAt
        subjectScope = conversation.subject.flatMap { subject in library.subjects.contains(subject) ? subject : nil }
        messages = conversation.messages.map { message in
            StudyChatMessage(role: message.isStudent ? .student : .thambi, text: message.text, sources: message.sources, citedNumbers: message.citedNumbers,
                             savedNotePath: message.savedNotePath.flatMap { FileManager.default.fileExists(atPath: $0) ? $0 : nil },
                             subjectScope: message.subject, format: message.format ?? .normal, costRupees: message.costRupees, localModel: message.localModel,
                             askedWith: message.askedWith, writtenAt: message.writtenAt, isSum: message.isSum ?? false)
        }
    }

    /// The last answer again, from scratch (with the marks now chosen, if the question names none).
    func regenerate(_ answerID: UUID) {
        guard !isAnswering, let answerIndex = messages.firstIndex(where: { $0.id == answerID }),
              answerIndex == messages.count - 1, answerIndex > 0,
              messages[answerIndex - 1].role == .student else { return }
        let question = messages[answerIndex - 1].text
        let scope = messages[answerIndex].subjectScope
        messages.removeSubrange((answerIndex - 1)...)
        subjectScope = scope
        ask(question, asksTheAI: true)
    }

    /// The button under an answer that was cut off: the rest of it, from the same materials.
    func goOn(after answerID: UUID) {
        guard !isAnswering, let answer = messages.last, answer.id == answerID else { return }
        subjectScope = answer.subjectScope
        ask(GoOn.question)
    }

    /// Only Write mode lets Thambi save. The title is the student's question.
    func saveAsNote(_ answerID: UUID) {
        guard mode.mayWrite || messages.first(where: { $0.id == answerID })?.modeUsed.mayWrite == true,
              let answerIndex = messages.firstIndex(where: { $0.id == answerID }), answerIndex > 0 else { return }
        let answer = messages[answerIndex]
        // The rest of an answer is filed under the question it continues, not under "go on".
        let question = GoOn.searchQuestion(messages[answerIndex - 1].text, earlier: messages[..<(answerIndex - 1)].filter { $0.role == .student }.map(\.text))
        var markdown = "# \(question.prefix(80))\n\n" + answer.text
        let cited = answer.sources.filter { answer.citedNumbers.contains($0.number) }
        if !cited.isEmpty {
            markdown += "\n\n## Sources\n" + cited.map { "- [\($0.number)] \($0.placeLabel)" }.joined(separator: "\n")
        }
        if let url = library.saveNote(title: String(question.prefix(60)), markdown: markdown, replacing: answer.savedNotePath) {
            messages[answerIndex].savedNotePath = url.path
            keepConversation()
        }
    }

    // MARK: The answer as it arrives

    private var gathering: (answerID: UUID, pieces: StreamGathering)?

    /// The answer so far. The page is drawn for it at most twelve times a second.
    private func showPartial(_ text: String, of answerID: UUID) {
        if gathering?.answerID != answerID {
            showWhatWaits()
            gathering = (answerID, StreamGathering())
        }
        switch gathering?.pieces.add(text, at: ProcessInfo.processInfo.systemUptime) {
        case .show(let latest): setText(latest, of: answerID)
        case .wait(let seconds):
            Task { [weak self] in
                try? await Task.sleep(for: .seconds(seconds))
                // The answer may have ended, and another begun, since.
                if self?.gathering?.answerID == answerID { self?.showWhatWaits() }
            }
        case .keep, nil: break
        }
    }

    private func showWhatWaits() {
        guard let answerID = gathering?.answerID, let latest = gathering?.pieces.turn(at: ProcessInfo.processInfo.systemUptime) else { return }
        setText(latest, of: answerID)
    }

    private func setText(_ text: String, of id: UUID) {
        guard let index = messages.firstIndex(where: { $0.id == id }) else { return }
        messages[index].text = text
    }

    /// Whatever else changes in an answer, the text that waits is put in first: an answer that was
    /// stopped or cut off keeps every word that arrived.
    private func update(_ id: UUID, _ change: (inout StudyChatMessage) -> Void) {
        if gathering?.answerID == id { showWhatWaits() }
        guard let index = messages.firstIndex(where: { $0.id == id }) else { return }
        change(&messages[index])
    }
}

private extension ArraySlice where Element == StudyChatMessage {
    /// The last few complete question-and-answer pairs, answers shortened.
    func pairsForHistory(maximumPairs: Int = 4, keepsTheEndOfTheLast: Bool = false) -> [(userPlaceholder: String, assistantResponse: String)] {
        var pairs: [(question: String, answer: String)] = []
        var pendingQuestion: String?
        for message in self {
            switch message.role {
            case .student: pendingQuestion = message.text
            case .thambi:
                if let question = pendingQuestion, !message.text.isEmpty, message.errorText == nil {
                    // Source numbers belong to that answer's passages; the next question gets new ones.
                    let withoutCitations = message.text.replacingOccurrences(of: #"\[\d{1,2}\]"#, with: "", options: .regularExpression)
                    pairs.append((question, withoutCitations))
                }
                pendingQuestion = nil
            }
        }
        return pairs.enumerated().suffix(maximumPairs).map { index, pair in
            (pair.question, HistoryPlan.shortened(pair.answer, keepsTheEnd: keepsTheEndOfTheLast && index == pairs.count - 1))
        }
    }
}
