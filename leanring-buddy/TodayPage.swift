//
//  TodayPage.swift
//  leanring-buddy
//
//  Today: what is due, today's plan, what to do next and how the week went. The first time, it
//  walks the student through adding a file, asking and taking a quiz.
//

import Charts
import SwiftUI

struct TodayPage: View {
    @ObservedObject var library: StudyLibraryStore
    @ObservedObject var chat: StudyChatModel
    @ObservedObject var practice: StudyPracticeStore
    @ObservedObject var planner: StudyPlanStore
    @ObservedObject var insights: StudyInsightsStore
    @ObservedObject var progress: StudyProgressStore
    @ObservedObject var social: StudySocialStore
    @Binding var page: MainWindowPage
    let onAdd: () -> Void

    @ObservedObject private var reminder = StudyReminder.shared
    @State private var guideIsHidden = StudyGuide.isHidden

    private var subjects: [String] { library.subjects.filter { $0 != StudyLibraryStore.notesSubject } }
    private var due: Int { practice.dueCards(subject: nil).count }
    private var tasks: [(plan: SavedStudyPlan, task: StudyPlanTask, isDone: Bool)] { planner.todaysTasks }
    private var hasMaterials: Bool { library.materials.contains { $0.kind != .note } }
    private var hasAnythingToDo: Bool { hasMaterials || due > 0 || !tasks.isEmpty || !examsAhead.isEmpty }
    private var showsGuide: Bool { !guideIsHidden && !(hasMaterials && StudyGuide.didAsk && StudyGuide.didQuiz) }

    private var suggestions: [StudyInsights.Suggestion] {
        StudyInsights.suggestions(
            dueCards: due, weak: insights.weakTopics(subject: nil, cards: practice.cards), subjects: subjects, lastPractised: insights.lastPractised)
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 36) {
                VStack(alignment: .leading, spacing: 6) {
                    Text(greeting)
                        .font(DS.Text.display)
                        .foregroundColor(DS.Colors.textPrimary)
                        .accessibilityAddTraits(.isHeader)
                    Text(subtitle)
                        .font(DS.font(13))
                        .foregroundColor(DS.Colors.textTertiary)
                }
                .dsArrival(order: 0)

                TodayAskBox(chat: chat, page: $page, hasMaterials: hasMaterials)
                    .dsArrival(order: 1)

                if showsGuide { guide.dsArrival(order: 2) }
                if hasAnythingToDo {
                    HStack(alignment: .top, spacing: 40) {
                        VStack(alignment: .leading, spacing: 32) {
                            if hasMaterials || due > 0 { nextSteps }
                            if !tasks.isEmpty { todaysPlan }
                            if !examsAhead.isEmpty { exams }
                        }
                        .frame(maxWidth: .infinity, alignment: .topLeading)
                        VStack(alignment: .leading, spacing: 24) {
                            week
                            if !studyingFriends.isEmpty { friends }
                            reminderRow
                        }
                        .frame(width: 248, alignment: .topLeading)
                    }
                    .dsArrival(order: 3)
                } else if !showsGuide {
                    DSEmptyState(systemImage: "sun.max", title: "Nothing waiting today",
                                 message: "Add notes, slides or a textbook and Thambi will suggest what to review each day.") {
                        WindowButton(title: "Add something you study", systemImage: "plus", prominence: .primary, action: onAdd)
                    }
                    .dsArrival(order: 2)
                }
            }
            .frame(maxWidth: 880, alignment: .topLeading)
            .padding(.horizontal, 48)
            .padding(.top, 56)
            .padding(.bottom, 48)
            .frame(maxWidth: .infinity, alignment: .top)
        }
        .onAppear {
            planner.loadIfNeeded()
            insights.loadIfNeeded()
            practice.loadIfNeeded()
        }
    }

    private var greeting: String {
        let hour = Calendar.current.component(.hour, from: Date())
        switch hour {
        case 4..<12: return "Good morning"
        case 12..<17: return "Good afternoon"
        default: return "Good evening"
        }
    }

    private var subtitle: String {
        let date = Date().formatted(.dateTime.weekday(.wide).day().month(.wide))
        let streak = progress.streak.current
        return streak > 1 ? "\(date). \(streak) days in a row." : date
    }

    // MARK: Guided start

    private var guide: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(alignment: .top, spacing: 12) {
                VStack(alignment: .leading, spacing: 3) {
                    Text("Get started").font(DS.font(15, .semibold)).foregroundColor(DS.Colors.textPrimary)
                    Text("About two minutes. Use your own file or the sample.").font(DS.Text.callout).foregroundColor(DS.Colors.textTertiary)
                }
                Spacer()
                WindowButton(title: "Skip", prominence: .plain) { StudyGuide.isHidden = true; guideIsHidden = true }
            }
            guideStep(1, "Add something you study", isDone: hasMaterials, isNext: !hasMaterials) {
                WindowButton(title: "Choose a file", prominence: hasMaterials ? .secondary : .primary, action: onAdd)
                if !StudySample.isAdded(in: library) { WindowButton(title: "Use the sample") { StudySample.add(to: library) } }
            }
            guideStep(2, "Ask one question about it", isDone: StudyGuide.didAsk, isNext: hasMaterials && !StudyGuide.didAsk) {
                WindowButton(title: "Ask", prominence: hasMaterials && !StudyGuide.didAsk ? .primary : .secondary, isEnabled: hasMaterials) {
                    chat.subjectScope = StudySample.isAdded(in: library) ? StudySample.subject : chat.subjectScope
                    chat.suggestedQuestion = StudySample.isAdded(in: library) ? "Why does round robin need a good quantum?" : nil
                    page = .ask
                }
            }
            guideStep(3, "Take a quick quiz", isDone: StudyGuide.didQuiz, isNext: StudyGuide.didAsk && !StudyGuide.didQuiz) {
                WindowButton(title: "Start quiz", prominence: StudyGuide.didAsk && !StudyGuide.didQuiz ? .primary : .secondary, isEnabled: hasMaterials) {
                    practice.startQuiz(subject: StudySample.isAdded(in: library) ? StudySample.subject : chat.subjectScope, count: 3)
                    page = .practice
                }
            }
            if StudySample.isAdded(in: library) {
                Button("Delete the sample subject") {
                    if chat.subjectScope == StudySample.subject { chat.subjectScope = nil }
                    StudySample.remove(from: library)
                }
                .buttonStyle(.plain).font(DS.Text.callout).foregroundColor(DS.Colors.textTertiary).pointerCursor()
                .padding(.leading, 40)
            }
        }
    }

    private func guideStep<Actions: View>(_ number: Int, _ title: String, isDone: Bool, isNext: Bool, @ViewBuilder actions: () -> Actions) -> some View {
        HStack(spacing: 12) {
            Group {
                if isDone { Image(systemName: "checkmark.circle.fill").foregroundColor(DS.Colors.success) }
                else {
                    Text("\(number)").font(DS.mono(12, .semibold)).foregroundColor(isNext ? DS.Colors.textOnAccent : DS.Colors.textTertiary)
                        .frame(width: 20, height: 20)
                        .background(Circle().fill(isNext ? DS.Colors.accent : Color.clear))
                        .overlay(Circle().strokeBorder(isNext ? Color.clear : DS.Colors.borderStrong, lineWidth: 1))
                }
            }
            .frame(width: 28)
            .accessibilityLabel(isDone ? "Step \(number), done" : "Step \(number)")
            Text(title).font(DS.font(14, isNext ? .medium : .regular)).foregroundColor(isDone ? DS.Colors.textTertiary : DS.Colors.textPrimary)
            Spacer()
            if !isDone { HStack(spacing: 8) { actions() } }
        }
        .frame(minHeight: 32)
    }

    // MARK: Next

    private var nextSteps: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Do next").font(DS.font(13, .semibold)).foregroundColor(DS.Colors.textPrimary).accessibilityAddTraits(.isHeader)
            VStack(spacing: 0) {
                ForEach(Array(suggestions.enumerated()), id: \.offset) { index, suggestion in
                    Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
                    suggestionRow(suggestion, isFirst: index == 0 && !showsGuide)
                }
                Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
            }
        }
    }

    private func suggestionRow(_ suggestion: StudyInsights.Suggestion, isFirst: Bool) -> some View {
        let row = content(of: suggestion)
        return HStack(spacing: 14) {
            VStack(alignment: .leading, spacing: 2) {
                Text(row.title).font(DS.Text.headline).foregroundColor(DS.Colors.textPrimary).fixedSize(horizontal: false, vertical: true)
                Text(row.detail).font(DS.Text.callout).foregroundColor(DS.Colors.textSecondary).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 8)
            WindowButton(title: row.button, prominence: isFirst ? .primary : .secondary, isEnabled: !practice.isWorking, action: row.action)
        }
        .padding(.vertical, 14)
    }

    private func content(of suggestion: StudyInsights.Suggestion) -> (title: String, detail: String, button: String, action: () -> Void) {
        switch suggestion {
        case .review(let count):
            return ("Review \(count) \(count == 1 ? "card" : "cards")", "Free. They are due just before you would forget them.", "Review", {
                chat.subjectScope = nil
                practice.wantsReview = true
                page = .practice
            })
        case .weakTopic(let subject, let topic):
            return ("Explain \(topic) back", "You miss questions on this most in \(subject). Teaching it shows the gap.", "Explain", {
                insights.startTeachBack(topic: topic, subject: subject)
                page = .practice
            })
        case .quiz(let subject):
            return ("Quiz yourself on \(subject)", "Five questions from your own materials, about ₹0.05.", "Start quiz", {
                chat.subjectScope = subject
                practice.startQuiz(subject: subject)
                page = .practice
            })
        case .addMaterials:
            return ("Add something you study", "Notes, slides, a textbook or photos of a page.", "Add", onAdd)
        }
    }

    // MARK: Plan and exams

    private var todaysPlan: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Today's plan").font(DS.font(13, .semibold)).foregroundColor(DS.Colors.textPrimary).accessibilityAddTraits(.isHeader)
            ForEach(Array(tasks.enumerated()), id: \.offset) { _, entry in
                PlanTaskToggle(title: entry.task.title, detail: entry.plan.subject, isDone: entry.isDone) {
                    planner.setDone(entry.task, on: StudyDay.key(for: Date()), planID: entry.plan.id, $0)
                }
            }
        }
    }

    private var examsAhead: [SavedStudyPlan] { planner.plans.filter { StudyDay.daysBetween(Date(), $0.examDate) >= 0 } }

    private var exams: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Exams").font(DS.font(13, .semibold)).foregroundColor(DS.Colors.textPrimary).accessibilityAddTraits(.isHeader)
            ForEach(examsAhead.prefix(5)) { plan in
                let days = StudyDay.daysBetween(Date(), plan.examDate)
                HStack {
                    Text(plan.subject).font(DS.font(13)).foregroundColor(DS.Colors.textPrimary)
                    Spacer()
                    Text(days == 0 ? "today" : (days == 1 ? "tomorrow" : "\(days) days"))
                        .font(DS.font(12)).monospacedDigit().foregroundColor(days <= 3 ? DS.Colors.warningText : DS.Colors.textSecondary)
                }
            }
        }
    }

    // MARK: Week

    private var weekDays: [(date: Date, minutes: Int, reviews: Int)] {
        (0..<7).reversed().compactMap { offset in
            Calendar.current.date(byAdding: .day, value: -offset, to: Calendar.current.startOfDay(for: Date())).map {
                let key = StudyDay.key(for: $0)
                return ($0, progress.minutesByDay[key] ?? 0, progress.reviewsByDay[key] ?? 0)
            }
        }
    }

    private var week: some View {
        let minutes = weekDays.reduce(0) { $0 + $1.minutes }
        let reviews = weekDays.reduce(0) { $0 + $1.reviews }
        let accuracy = StudyInsights.accuracy(insights.attempts, days: 7, now: Date())
        return VStack(alignment: .leading, spacing: 10) {
            Text("This week").font(DS.font(13, .semibold)).foregroundColor(DS.Colors.textPrimary)
            if minutes == 0 && reviews == 0 {
                Text("Focus sessions and reviews show up here.").font(DS.font(12)).foregroundColor(DS.Colors.textTertiary)
            } else {
                Chart(weekDays, id: \.date) { day in
                    BarMark(x: .value("Day", day.date, unit: .day), y: .value("Minutes", day.minutes)).foregroundStyle(DS.Colors.cool).cornerRadius(2)
                }
                .chartXAxis { AxisMarks(values: .stride(by: .day)) { _ in AxisValueLabel(format: .dateTime.weekday(.narrow)).font(DS.font(10)) } }
                .chartYAxis { AxisMarks(position: .leading, values: .automatic(desiredCount: 3)) { _ in AxisGridLine().foregroundStyle(DS.Colors.borderSubtle); AxisValueLabel().font(DS.font(10)) } }
                .frame(height: 90)
                .accessibilityLabel("Focus minutes each day this week, \(minutes) in all")
                Text("\(StudyTimerRules.durationLabel(minutes: minutes)) of focus, \(reviews) answered\(accuracy.total > 0 ? ", \(accuracy.right) of \(accuracy.total) quiz answers right" : "").")
                    .font(DS.font(12)).foregroundColor(DS.Colors.textSecondary).fixedSize(horizontal: false, vertical: true)
            }
        }
    }

    private var studyingFriends: [StudyFriend] { social.isEnabled ? social.sortedFriends.filter { social.isOnline($0) } : [] }

    private var friends: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Friends studying").font(DS.font(13, .semibold)).foregroundColor(DS.Colors.textPrimary)
            ForEach(studyingFriends.prefix(4)) { friend in
                Button { page = .friends } label: {
                    HStack {
                        Text(friend.name).font(DS.font(13)).foregroundColor(DS.Colors.textPrimary)
                        Spacer()
                        Text(friend.status?.line() ?? "online").font(DS.font(12)).foregroundColor(DS.Colors.textTertiary).lineLimit(1)
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain).pointerCursor()
            }
        }
    }

    private var reminderRow: some View {
        VStack(alignment: .leading, spacing: 8) {
            Toggle(isOn: Binding(get: { reminder.isOn }, set: { reminder.setOn($0) })) {
                Text("Remind me daily").font(DS.font(13, .semibold)).foregroundColor(DS.Colors.textPrimary)
            }
            .toggleStyle(.switch).controlSize(.small).tint(DS.Colors.accent)
            if reminder.isOn {
                DatePicker("Time", selection: Binding(
                    get: { Calendar.current.date(bySettingHour: reminder.minutesOfDay / 60, minute: reminder.minutesOfDay % 60, second: 0, of: Date()) ?? Date() },
                    set: { let parts = Calendar.current.dateComponents([.hour, .minute], from: $0); reminder.minutesOfDay = (parts.hour ?? 19) * 60 + (parts.minute ?? 0) }
                ), displayedComponents: .hourAndMinute).labelsHidden()
            }
            Text(reminder.wasRefused ? "Turn on notifications for Thambi in System Settings first." : "Only on days with cards or plan tasks waiting.")
                .font(DS.font(12)).foregroundColor(reminder.wasRefused ? DS.Colors.warningText : DS.Colors.textTertiary)
                .fixedSize(horizontal: false, vertical: true)
        }
    }
}

/// The question box on Today. Return asks and moves to the Ask page, where the answer arrives.
struct TodayAskBox: View {
    @ObservedObject var chat: StudyChatModel
    @Binding var page: MainWindowPage
    let hasMaterials: Bool

    @State private var question = ""
    @FocusState private var isFocused: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var canAsk: Bool { !question.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && !chat.isAnswering }

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: DS.CornerRadius.extraLarge, style: .continuous)
        HStack(alignment: .center, spacing: 10) {
            ThambiMascot(mood: isFocused ? .listening : .idle, size: 20)
            TextField(hasMaterials ? "Ask about your materials" : "Ask a question", text: $question)
                .textFieldStyle(.plain)
                .font(DS.font(15))
                .foregroundColor(DS.Colors.textPrimary)
                .focused($isFocused)
                .onSubmit(send)
                .accessibilityLabel("Question")
            Text(chat.subjectScope ?? "All subjects")
                .font(DS.font(12))
                .foregroundColor(DS.Colors.textTertiary)
                .lineLimit(1)
            Button(action: send) {
                Image(systemName: "arrow.up")
                    .font(DS.font(13, .semibold))
                    .foregroundColor(canAsk ? DS.Colors.textOnInk : DS.Colors.textTertiary)
                    .frame(width: 28, height: 28)
                    .background(Circle().fill(canAsk ? DS.Colors.ink : DS.Colors.surface2))
                    .contentShape(Circle())
            }
            .buttonStyle(.plain)
            .disabled(!canAsk)
            .pointerCursor(isEnabled: canAsk)
            .accessibilityLabel("Ask")
            .animation(DS.Motion.choose(DS.Motion.snappy, reduceMotion: reduceMotion), value: canAsk)
        }
        .padding(.leading, 14)
        .padding(.trailing, 8)
        .frame(height: 52)
        .background(shape.fill(DS.Colors.well))
        .overlay(shape.strokeBorder(isFocused ? DS.Colors.accent.opacity(0.6) : DS.Colors.borderStrong.opacity(0.7), lineWidth: isFocused ? 1.5 : 1))
        .shadow(color: .black.opacity(isFocused ? 0.08 : 0.04), radius: isFocused ? 10 : 4, y: 2)
        .animation(DS.Motion.choose(DS.Motion.settle, reduceMotion: reduceMotion), value: isFocused)
    }

    private func send() {
        guard canAsk else { return }
        let text = question
        question = ""
        // A skill ("/quiz osmosis") is finished in the Ask box, which knows the skills.
        if text.hasPrefix("/") { chat.suggestedQuestion = text } else { chat.ask(text) }
        page = .ask
    }
}
