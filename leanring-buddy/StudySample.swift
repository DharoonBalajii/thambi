//
//  StudySample.swift
//  leanring-buddy
//
//  A small sample subject to try Thambi with, written for this app (nothing copied), and the
//  three steps of the guided start.
//

import Foundation

@MainActor
enum StudySample {
    static let subject = "Sample: Operating systems"

    static func add(to library: StudyLibraryStore) {
        let folder = StudyLibraryStore.baseDirectory.appendingPathComponent("Sample", isDirectory: true)
        let file = folder.appendingPathComponent("Processes and scheduling.md")
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        guard (try? text.write(to: file, atomically: true, encoding: .utf8)) != nil else { return }
        library.add([file], subject: subject)
    }

    static func isAdded(in library: StudyLibraryStore) -> Bool { library.materials.contains { $0.subject == subject } }

    static func remove(from library: StudyLibraryStore) {
        for material in library.materials where material.subject == subject { library.remove(material) }
        let practice = StudyPracticeStore.shared
        for card in practice.cards where card.subject == subject { practice.delete(card.id) }
        for plan in StudyPlanStore.shared.plans where plan.subject == subject { StudyPlanStore.shared.remove(plan.id) }
        StudyInsightsStore.shared.forget(subject: subject)
        try? FileManager.default.removeItem(at: StudyLibraryStore.baseDirectory.appendingPathComponent("Sample", isDirectory: true))
    }

    private static let text = """
    # Processes and scheduling

    ## Process and program

    A program is a file of instructions stored on disk. A process is a program being run: it has its own memory, open files, program counter and registers. The same program can be running as many processes at once. The operating system keeps what it knows about each process in a process control block (PCB), which holds the process identifier, its state, the saved registers, its priority and the memory it may use.

    ## Process states

    A process is new while it is being created, ready when it could run but is waiting for the processor, running while its instructions are executed, waiting when it needs something slow such as a disk read, and terminated when it has finished. A process moves from running to ready when its time is used up, and from waiting to ready when what it waited for arrives. It never goes straight from waiting to running, because the scheduler must pick it first.

    ## Context switch

    A context switch is the work of stopping one process and starting another. The operating system saves the registers of the old process in its PCB and loads those of the new one. No useful work is done during a switch, so it is pure overhead; a typical switch takes a few microseconds. Switching too often wastes the processor.

    ## Scheduling algorithms

    First come, first served (FCFS) runs processes in the order they arrive. It is simple, but one long process makes every later one wait: this is the convoy effect. Shortest job first (SJF) runs the process with the smallest next burst. It gives the smallest average waiting time of any non-preemptive method, but the length of the next burst can only be estimated, and long processes may starve.

    Round robin gives each ready process a fixed time, the quantum, and then moves on. A quantum that is too large behaves like FCFS; one that is too small spends most of the time on context switches. Priority scheduling runs the most important process first. Low priority processes can starve, and ageing fixes this by raising the priority of a process the longer it waits.

    ## Waiting time and turnaround time

    Turnaround time is the time from arrival to completion: turnaround = completion - arrival. Waiting time is the part of that spent in the ready queue: waiting = turnaround - burst. For three processes arriving together with bursts of 24, 3 and 3 milliseconds, FCFS gives waiting times of 0, 24 and 27, an average of 17 milliseconds. Running the short ones first gives 6, 0 and 3, an average of 3 milliseconds.

    ## Deadlock

    A deadlock is a set of processes each waiting for something held by another in the set, so none can go on. Four conditions must all hold: mutual exclusion, hold and wait, no preemption and circular wait. Breaking any one prevents deadlock. Giving every resource a number and always asking for them in rising order breaks circular wait.
    """
}

/// What the guided start has seen the student do.
nonisolated enum StudyGuide {
    private static let askedKey = "guideDidAsk"
    private static let quizKey = "guideDidQuiz"
    private static let hiddenKey = "guideHidden"

    static var didAsk: Bool {
        get { UserDefaults.standard.bool(forKey: askedKey) }
        set { UserDefaults.standard.set(newValue, forKey: askedKey) }
    }
    static var didQuiz: Bool {
        get { UserDefaults.standard.bool(forKey: quizKey) }
        set { UserDefaults.standard.set(newValue, forKey: quizKey) }
    }
    static var isHidden: Bool {
        get { UserDefaults.standard.bool(forKey: hiddenKey) }
        set { UserDefaults.standard.set(newValue, forKey: hiddenKey) }
    }
}
