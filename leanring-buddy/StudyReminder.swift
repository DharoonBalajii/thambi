//
//  StudyReminder.swift
//  leanring-buddy
//
//  A daily reminder at a time the student chooses, saying how many cards will be due. Off until
//  turned on. The next week is scheduled on this Mac; a day with nothing due stays quiet.
//

import Combine
import Foundation
import UserNotifications

nonisolated enum StudyReminderPlan {
    /// The reminders for the next `days` days: one a day at hour:minute, only when something is
    /// due by then, never in the past.
    static func upcoming(dueDates: [Date], planTasks: [String: Int], hour: Int, minute: Int, days: Int = 7, now: Date, calendar: Calendar = .current) -> [(date: Date, body: String)] {
        (0..<days).compactMap { offset in
            guard let day = calendar.date(byAdding: .day, value: offset, to: calendar.startOfDay(for: now)),
                  let date = calendar.date(bySettingHour: hour, minute: minute, second: 0, of: day), date > now else { return nil }
            let cards = dueDates.filter { $0 <= date }.count
            let tasks = planTasks[StudyDay.key(for: day, calendar: calendar)] ?? 0
            var parts: [String] = []
            if cards > 0 { parts.append("\(cards) \(cards == 1 ? "card" : "cards") to review") }
            if tasks > 0 { parts.append("\(tasks) \(tasks == 1 ? "task" : "tasks") on today's plan") }
            return parts.isEmpty ? nil : (date, parts.joined(separator: " and ") + ".")
        }
    }
}

@MainActor
final class StudyReminder: ObservableObject {
    static let shared = StudyReminder()

    @Published private(set) var isOn = UserDefaults.standard.bool(forKey: "studyReminderOn")
    @Published private(set) var wasRefused = false
    @Published var minutesOfDay: Int = (UserDefaults.standard.object(forKey: "studyReminderMinutes") as? Int) ?? 19 * 60 {
        didSet { UserDefaults.standard.set(minutesOfDay, forKey: "studyReminderMinutes"); reschedule() }
    }

    private static let identifierPrefix = "thambi-study-"

    func setOn(_ on: Bool) {
        guard on else {
            apply(false)
            return
        }
        Task {
            let allowed = (try? await UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound])) ?? false
            wasRefused = !allowed
            apply(allowed)
        }
    }

    private func apply(_ on: Bool) {
        isOn = on
        UserDefaults.standard.set(on, forKey: "studyReminderOn")
        reschedule()
    }

    /// Called when cards or plans change, at launch and when settings change.
    func reschedule() {
        let center = UNUserNotificationCenter.current()
        let identifiers = (0..<7).map { "\(Self.identifierPrefix)\($0)" }
        center.removePendingNotificationRequests(withIdentifiers: identifiers)
        guard isOn else { return }
        StudyPracticeStore.shared.loadIfNeeded()
        StudyPlanStore.shared.loadIfNeeded()
        var tasks: [String: Int] = [:]
        for plan in StudyPlanStore.shared.plans {
            for day in plan.days { tasks[day.dayKey, default: 0] += day.tasks.filter { !plan.doneTaskIDs.contains($0.id(on: day.dayKey)) }.count }
        }
        let upcoming = StudyReminderPlan.upcoming(dueDates: StudyPracticeStore.shared.cards.map(\.due), planTasks: tasks,
                                                  hour: minutesOfDay / 60, minute: minutesOfDay % 60, now: Date())
        for (index, reminder) in upcoming.enumerated() {
            let content = UNMutableNotificationContent()
            content.title = "Time to study"
            content.body = reminder.body
            content.sound = .default
            let parts = Calendar.current.dateComponents([.year, .month, .day, .hour, .minute], from: reminder.date)
            center.add(UNNotificationRequest(identifier: identifiers[index], content: content,
                                             trigger: UNCalendarNotificationTrigger(dateMatching: parts, repeats: false)))
        }
    }
}
