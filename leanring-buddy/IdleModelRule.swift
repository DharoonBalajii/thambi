//
//  IdleModelRule.swift
//  leanring-buddy
//
//  When a model that takes a few hundred megabytes may leave the memory: ten minutes after its last
//  use, and never under somebody. The same rules as IdleModel.cs on Windows. Pure: the caller brings
//  the clock, and does the loading and letting go.
//

nonisolated struct IdleModelRule {
    static let idleSeconds = 10 * 60.0

    /// Sentences that are being made or wait for it, and answers and revisions with more to say.
    private var users = 0
    private var isLoaded = false
    private var lastUse = 0.0
    /// One look at a time is planned, however many sentences end.
    private var isLookPlanned = false

    enum Look: Equatable { case letGo, again(inSeconds: Double), nothing }

    mutating func began() { users += 1 }

    mutating func loaded() { isLoaded = true }

    /// Somebody is done. Returns in how many seconds to `look`, or nil when there is no need to.
    mutating func ended(at now: Double) -> Double? {
        users -= 1
        lastUse = now
        guard isLoaded, users == 0, !isLookPlanned else { return nil }
        isLookPlanned = true
        return Self.idleSeconds
    }

    /// After `letGo` the model counts as gone; the next use loads it again.
    mutating func look(at now: Double) -> Look {
        isLookPlanned = false
        // While somebody uses it, the end of that use plans the next look.
        guard isLoaded, users == 0 else { return .nothing }
        let left = lastUse + Self.idleSeconds - now
        guard left <= 0 else {
            isLookPlanned = true
            return .again(inSeconds: left)
        }
        isLoaded = false
        return .letGo
    }
}
