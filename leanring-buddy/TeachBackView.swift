//
//  TeachBackView.swift
//  leanring-buddy
//
//  Practice by teaching: the student explains a topic, Thambi shows what was left out and asks
//  two follow-ups. And the mistake notebook: every missed question with the correct idea.
//

import SwiftUI

struct TeachBackView: View {
    @ObservedObject var insights: StudyInsightsStore

    var body: some View {
        ScrollView {
            if let session = insights.teachBack {
                VStack(alignment: .leading, spacing: 16) {
                    if let review = session.review { results(session, review) } else { explain(session) }
                }
                .frame(maxWidth: 680, alignment: .leading)
                .padding(.horizontal, 28).padding(.bottom, 28)
                .frame(maxWidth: .infinity)
            }
        }
    }

    private func text(_ path: WritableKeyPath<StudyInsightsStore.TeachBackSession, String>) -> Binding<String> {
        Binding(get: { insights.teachBack?[keyPath: path] ?? "" }, set: { insights.teachBack?[keyPath: path] = $0 })
    }

    @ViewBuilder
    private func explain(_ session: StudyInsightsStore.TeachBackSession) -> some View {
        TextField("The topic, for example deadlock", text: text(\.topic))
            .textFieldStyle(.plain).font(DS.font(20, .semibold)).foregroundColor(DS.Colors.textPrimary)
            .accessibilityLabel("Topic")
        Text("Explain it as if a friend missed the class. Any language. You can speak it: hold Option and Command and talk.")
            .font(DS.font(13)).foregroundColor(DS.Colors.textSecondary)
        TextEditor(text: text(\.explanation))
            .font(DS.font(14)).foregroundColor(DS.Colors.textPrimary).scrollContentBackground(.hidden)
            .padding(10).frame(height: 220)
            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).fill(DS.Colors.well))
            .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).strokeBorder(DS.Colors.borderStrong, lineWidth: 1))
            .accessibilityLabel("Your explanation")
        if let error = insights.errorText { Text(error).font(DS.font(13)).foregroundColor(DS.Colors.destructiveText) }
        HStack(spacing: 10) {
            WindowButton(title: insights.isWorking ? "Reading it" : "Find the gaps", prominence: .primary, isEnabled: !insights.isWorking) { insights.reviewExplanation() }
                .keyboardShortcut(.return, modifiers: .command)
            Text("About ₹0.03").font(DS.font(12)).foregroundColor(DS.Colors.textTertiary)
        }
    }

    @ViewBuilder
    private func results(_ session: StudyInsightsStore.TeachBackSession, _ review: TeachBackReview) -> some View {
        Text(session.topic).font(DS.font(20, .semibold)).foregroundColor(DS.Colors.textPrimary)
        points("You explained", review.gotRight, icon: "checkmark.circle.fill", color: DS.Colors.success)
        points("You left out", review.missing, icon: "circle.dashed", color: DS.Colors.warningText)
        points("Not correct", review.wrong, icon: "xmark.circle.fill", color: DS.Colors.destructiveText)
        ForEach(Array(review.followUps.enumerated()), id: \.offset) { index, followUp in
            FollowUpView(insights: insights, index: index, followUp: followUp).id("\(session.topic)-\(index)")
        }
        HStack(spacing: 8) {
            WindowButton(title: "Explain it again", prominence: .primary) { insights.startTeachBack(topic: session.topic, subject: session.subject) }
            WindowButton(title: "Done") { insights.endTeachBack() }
            Spacer()
            Text(StudyCost.label(rupees: session.costRupees)).font(.system(size: 11, design: .monospaced)).foregroundColor(DS.Colors.textTertiary)
        }
    }

    @ViewBuilder
    private func points(_ title: String, _ items: [String], icon: String, color: Color) -> some View {
        if !items.isEmpty {
            VStack(alignment: .leading, spacing: 8) {
                Text(title).font(DS.font(13, .semibold)).foregroundColor(DS.Colors.textPrimary)
                ForEach(items, id: \.self) { item in
                    HStack(alignment: .firstTextBaseline, spacing: 9) {
                        Image(systemName: icon).font(.system(size: 12)).foregroundColor(color).accessibilityHidden(true)
                        Text(item).font(DS.font(14)).foregroundColor(DS.Colors.textPrimary).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                    }
                }
            }
        }
    }
}

private struct FollowUpView: View {
    @ObservedObject var insights: StudyInsightsStore
    let index: Int
    let followUp: TeachBackReview.FollowUp
    @State private var showsAnswer = false

    var body: some View {
        let mark = insights.teachBack?.followUpMarks[index]
        VStack(alignment: .leading, spacing: 10) {
            Text(followUp.question).font(DS.font(15, .medium)).foregroundColor(DS.Colors.textPrimary).fixedSize(horizontal: false, vertical: true)
            TextField("Your answer", text: Binding(get: { insights.teachBack?.followUpAnswers[index] ?? "" }, set: { insights.teachBack?.followUpAnswers[index] = $0 }), axis: .vertical)
                .textFieldStyle(.plain).font(DS.font(13)).lineLimit(1...4).padding(9)
                .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.well))
                .disabled(showsAnswer)
            if showsAnswer {
                Text(followUp.answer).font(DS.font(13)).foregroundColor(DS.Colors.textSecondary).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                if let mark {
                    Text(mark == .correct ? "Got it" : "Added to your mistakes and flashcards").font(DS.font(12)).foregroundColor(mark == .correct ? DS.Colors.success : DS.Colors.textTertiary)
                } else {
                    HStack(spacing: 8) {
                        WindowButton(title: "I got it") { insights.markFollowUp(index, .correct) }
                        WindowButton(title: "Partly") { insights.markFollowUp(index, .partly) }
                        WindowButton(title: "I missed it") { insights.markFollowUp(index, .wrong) }
                    }
                }
            } else {
                WindowButton(title: "Show the answer") { showsAnswer = true }
            }
        }
        .padding(14).frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).fill(DS.Colors.surface1))
    }
}

// MARK: - Mistake notebook

struct MistakeNotebookView: View {
    @ObservedObject var insights: StudyInsightsStore
    @ObservedObject var practice: StudyPracticeStore
    let subject: String?

    private var mistakes: [StudyAttempt] { insights.mistakes(subject: subject) }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                if mistakes.isEmpty {
                    Text("No open mistakes\(subject.map { " in \($0)" } ?? "").").font(DS.font(16, .semibold)).foregroundColor(DS.Colors.textPrimary)
                    Text("Questions you miss in quizzes and teach-back collect here, with the correct idea.").font(DS.font(13)).foregroundColor(DS.Colors.textSecondary)
                } else {
                    HStack {
                        Text("\(mistakes.count) to put right. Answer one correctly and it leaves the notebook.").font(DS.font(13)).foregroundColor(DS.Colors.textSecondary)
                        Spacer()
                        WindowButton(title: "Retry \(min(mistakes.count, 10))", prominence: .primary) { practice.startMistakeQuiz(Array(mistakes.prefix(10))) }
                            .help("Free: you mark yourself")
                    }
                    ForEach(mistakes) { mistake in
                        VStack(alignment: .leading, spacing: 7) {
                            HStack(alignment: .firstTextBaseline) {
                                Text(mistake.question).font(DS.font(14, .medium)).foregroundColor(DS.Colors.textPrimary).fixedSize(horizontal: false, vertical: true)
                                Spacer(minLength: 12)
                                Button("Learned it") { insights.resolve(mistake.id) }
                                    .buttonStyle(.plain).font(DS.font(12, .medium)).foregroundColor(DS.Colors.textSecondary).pointerCursor()
                                    .accessibilityLabel("Mark as learned: \(mistake.question)")
                            }
                            if !mistake.expected.isEmpty { Text(mistake.expected).font(DS.font(13)).foregroundColor(DS.Colors.textSecondary).textSelection(.enabled).fixedSize(horizontal: false, vertical: true) }
                            if !mistake.studentAnswer.isEmpty { Text("You wrote: \(mistake.studentAnswer)").font(DS.font(12)).foregroundColor(DS.Colors.textTertiary).lineLimit(3) }
                            Text("\(mistake.subject), \(mistake.topic)\(mistake.wasSure ? ". You were sure of this one." : "")").font(DS.font(11)).foregroundColor(mistake.wasSure ? DS.Colors.warningText : DS.Colors.textTertiary)
                        }
                        .padding(.vertical, 8)
                        Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
                    }
                }
            }
            .frame(maxWidth: 720, alignment: .leading)
            .padding(.horizontal, 28).padding(.bottom, 28)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }
}

/// Topics missed most, weakest first.
struct WeakTopicList: View {
    let topics: [WeakTopic]
    let onExplain: (WeakTopic) -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Weakest topics").font(DS.font(13, .semibold)).foregroundColor(DS.Colors.textPrimary)
            ForEach(Array(topics.prefix(6).enumerated()), id: \.offset) { _, topic in
                HStack(spacing: 14) {
                    VStack(alignment: .leading, spacing: 4) {
                        Text(topic.topic).font(DS.font(13)).foregroundColor(DS.Colors.textPrimary).lineLimit(1)
                        GeometryReader { proxy in
                            ZStack(alignment: .leading) {
                                Capsule().fill(DS.Colors.surface3)
                                Capsule().fill(topic.weakness >= 0.6 ? DS.Colors.destructive : DS.Colors.warning).frame(width: proxy.size.width * topic.weakness)
                            }
                        }
                        .frame(height: 4).accessibilityHidden(true)
                    }
                    Text("\(topic.percentRight)% of \(topic.attempts)").font(.system(size: 12, design: .monospaced)).foregroundColor(DS.Colors.textTertiary).frame(width: 84, alignment: .trailing)
                        .accessibilityLabel("\(topic.percentRight) percent right of \(topic.attempts) answers")
                    WindowButton(title: "Explain it") { onExplain(topic) }
                }
            }
        }
    }
}
