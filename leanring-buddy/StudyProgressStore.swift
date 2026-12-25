//
//  StudyProgressStore.swift
//  leanring-buddy
//
//  Study days, reviews and focus minutes, kept in UserDefaults on this Mac. They leave it only when
//  the student sends them to the phone (PhoneSync.swift). The streak counts days in a row with any
//  study, on this Mac or on another device of the student.
//

import AppKit
import Combine
import Foundation

@MainActor
final class StudyProgressStore: ObservableObject {
    static let shared = StudyProgressStore()

    private static let activeDaysKey = "studyActiveDays"
    private static let reviewsKey = "studyReviewsByDay"
    private static let minutesKey = "studyMinutesByDay"

    @Published private(set) var activeDays: Set<String> = Set(UserDefaults.standard.stringArray(forKey: activeDaysKey) ?? [])
    @Published private(set) var reviewsByDay: [String: Int] = (UserDefaults.standard.dictionary(forKey: reviewsKey) as? [String: Int]) ?? [:]
    @Published private(set) var minutesByDay: [String: Int] = (UserDefaults.standard.dictionary(forKey: minutesKey) as? [String: Int]) ?? [:]

    /// Study days of the student's phone and other computers. Shown together with this Mac's own, and
    /// never sent as this Mac's.
    @Published private(set) var otherDevices: [SyncDay] = []

    /// Worked out again only when a day is added or the day changes, not on every redraw.
    @Published private(set) var streak: (current: Int, longest: Int) = (0, 0)
    /// The day it is now. Changing at midnight, it redraws every page that shows "today".
    @Published private(set) var today = StudyDay.key(for: Date())
    private var dayObservers: [NSObjectProtocol] = []

    var reviewsToday: Int { reviews(on: today) }
    var minutesToday: Int { minutes(on: today) }

    private init() {
        updateStreak()
        // The first also comes after waking, when midnight passed while the Mac slept.
        for change in [Notification.Name.NSCalendarDayChanged, .NSSystemTimeZoneDidChange, .NSSystemClockDidChange] {
            dayObservers.append(NotificationCenter.default.addObserver(forName: change, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.checkDay() }
            })
        }
    }

    private func checkDay() {
        let day = StudyDay.key(for: Date())
        guard day != today else { return }
        today = day
        updateStreak()
    }

    private func updateStreak() {
        let latest = StudyStreak.compute(activeDays: activeDays.union(otherDevices.filter(\.isActive).map(\.day)), today: Date())
        if latest != streak { streak = latest }
    }

    /// On all devices together.
    func reviews(on day: String) -> Int { otherDevices.reduce(reviewsByDay[day] ?? 0) { $1.day == day ? $0 + $1.reviews : $0 } }
    func minutes(on day: String) -> Int { otherDevices.reduce(minutesByDay[day] ?? 0) { $1.day == day ? $0 + $1.minutes : $0 } }

    func showOtherDevices(_ days: [SyncDay]) {
        guard days != otherDevices else { return }
        otherDevices = days
        updateStreak()
    }

    func recordReview() {
        checkDay()
        reviewsByDay[today, default: 0] += 1
        markActive(today)
        UserDefaults.standard.set(reviewsByDay, forKey: Self.reviewsKey)
    }

    /// The minutes of one focus session, by day (`StudyTimerRules.credit`).
    func recordFocus(_ credit: [(day: String, minutes: Int)]) {
        guard !credit.isEmpty else { return }
        checkDay()
        var minutes = minutesByDay
        for part in credit { minutes[part.day, default: 0] += part.minutes }
        minutesByDay = minutes
        credit.forEach { markActive($0.day) }
        UserDefaults.standard.set(minutesByDay, forKey: Self.minutesKey)
    }

    private func markActive(_ day: String) {
        guard !activeDays.contains(day) else { return }
        activeDays.insert(day)
        UserDefaults.standard.set(Array(activeDays).sorted(), forKey: Self.activeDaysKey)
        updateStreak()
    }
}

/// One focus session at a time: a countdown that, when it ends, adds its minutes to the day.
@MainActor
final class StudyFocusTimer: ObservableObject {
    static let shared = StudyFocusTimer()
    static let changedNotification = Notification.Name("ThambiFocusTimerChanged")

    @Published private(set) var endsAt: Date?
    @Published private(set) var startedAt: Date?
    @Published private(set) var subject: String?
    @Published private(set) var minutes = StudyTimerRules.defaultFocusMinutes
    /// Set when a session has just finished, for the "well done" line.
    @Published var lastFinishedMinutes: Int?

    /// Only looks whether the time is up. The clock on screen is drawn by the views that show it
    /// (`FocusClock`), so nothing else redraws while a session runs.
    private var ticker: Timer?
    /// Stands still while the Mac sleeps, unlike the clock on the wall.
    private var uptimeAtStart: TimeInterval = 0

    var isRunning: Bool { endsAt != nil }
    func remainingSeconds(at now: Date) -> Int { endsAt.map { StudyTimerRules.remainingSeconds(until: $0, at: now) } ?? 0 }
    func progress(at now: Date) -> Double {
        guard let startedAt, let endsAt else { return 0 }
        return min(1, max(0, now.timeIntervalSince(startedAt) / endsAt.timeIntervalSince(startedAt)))
    }

    func start(minutes: Int, subject: String?) {
        let start = Date()
        self.minutes = minutes
        self.subject = subject
        startedAt = start
        endsAt = start.addingTimeInterval(Double(minutes) * 60)
        uptimeAtStart = ProcessInfo.processInfo.systemUptime
        lastFinishedMinutes = nil
        ticker?.invalidate()
        // Every second rather than once at the end: a timer waits out sleep, the end of a session doesn't.
        ticker = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.tick() }
        }
        ticker?.tolerance = 0.2
        NotificationCenter.default.post(name: Self.changedNotification, object: nil)
    }

    /// Stopping early still counts the whole minutes studied. Quitting stops it too.
    func stop() { finish(completed: false) }

    /// Ends the session and counts nothing: everything is being erased.
    func forget() {
        ticker?.invalidate()
        ticker = nil
        endsAt = nil
        startedAt = nil
    }

    private func tick() {
        if let endsAt, Date() >= endsAt { finish(completed: true) }
    }

    private func finish(completed: Bool) {
        guard let startedAt, let endsAt else { return }
        let credit = StudyTimerRules.credit(from: startedAt, to: min(Date(), endsAt),
                                            awakeSeconds: ProcessInfo.processInfo.systemUptime - uptimeAtStart, plannedMinutes: minutes)
        forget()
        StudyProgressStore.shared.recordFocus(credit)
        if completed {
            // Nothing to praise when the Mac slept through all of it.
            let counted = credit.reduce(0) { $0 + $1.minutes }
            lastFinishedMinutes = counted > 0 ? counted : nil
            NSSound(named: "Glass")?.play()
        }
        NotificationCenter.default.post(name: Self.changedNotification, object: nil)
    }
}
