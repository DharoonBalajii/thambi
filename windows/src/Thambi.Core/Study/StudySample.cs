namespace Thambi.Core.Study;

/// <summary>
/// A small sample subject to try Thambi with (StudySample.swift), written for this app, nothing
/// copied. SampleSubject in Thambi.Services adds it to the library and takes it out again.
/// </summary>
public static class StudySample
{
    public const string Subject = "Sample: Operating systems";
    public const string FileName = "Processes and scheduling.md";

    /// <summary>The same text as on the Mac; a test compares the two.</summary>
    public static readonly string Text = """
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
        """.ReplaceLineEndings("\n");
}

/// <summary>The guided start on Today: add something you study, ask one question about it, take a quick quiz.</summary>
public static class StudyGuide
{
    /// <summary>Filled in for the student while only the sample subject is there.</summary>
    public const string SampleQuestion = "Why does round robin need a good quantum?";
    public const int QuizQuestions = 3;

    /// <summary>Shown until all three steps are done, or the student hides it.</summary>
    public static bool ShouldShow(bool isHidden, bool hasMaterials, bool didAsk, bool didQuiz) => !isHidden && !(hasMaterials && didAsk && didQuiz);
}
