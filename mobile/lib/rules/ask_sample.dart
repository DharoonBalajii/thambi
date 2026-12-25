// A small sample to try Thambi with before there is anything of the student's own: one note and one
// exam, written for this app (the same subject as the Mac's StudySample.swift, shorter). They stay on
// this phone, and so do flashcards made from the note: the store never marks their ids to be sent.
// Pure Dart, unit-tested.
import 'exam.dart';

const sampleNoteId = 'sample-note';
const sampleExamId = 'sample-exam';

/// Never sent anywhere, also not after the student changed them.
const staysOnThisPhone = {sampleNoteId, sampleExamId};

/// Cards need a UUID, so the ones made from the sample note all start with this one.
const sampleCardStart = '5a3b1e00-5a3b-4a3b-8a3b-';

/// The id of a card made from the sample note. [uuid] is a new one: its last part is used.
String sampleCardId(String uuid) => '$sampleCardStart${uuid.substring(24)}';

bool isSample(String id) => staysOnThisPhone.contains(id) || id.startsWith(sampleCardStart);

const _sampleSubject = 'Sample: Operating systems';

Exam sampleExam(DateTime today) => Exam(
      id: sampleExamId,
      subject: _sampleSubject,
      date: dateKey(DateTime(today.year, today.month, today.day + 10)),
      start: '10:00',
      end: '13:00',
      venue: 'Hall 2',
    );

const sampleNote = '''
# Sample: Processes and scheduling

This note was written for you to try Thambi with. Open the menu above to ask about it or to listen to it.

## Process and program

A **program** is a file of instructions stored on disk. A **process** is a program being run: it has its own memory, open files, program counter and registers. The operating system keeps what it knows about each process in a **process control block (PCB)**.

## Process states

- New: it is being created.
- Ready: it could run, but it is waiting for the processor.
- Running: its instructions are being executed.
- Waiting: it needs something slow, such as a disk read.
- Terminated: it has finished.

A process never goes straight from waiting to running, because the scheduler must pick it first.

## Scheduling algorithms

| Method | Good | Weak point |
|---|---|---|
| First come, first served | Simple | One long process makes all others wait |
| Shortest job first | Smallest average waiting time | Long processes may never run |
| Round robin | Fair to everyone | A short quantum wastes time on switches |

## Waiting time

Turnaround time is the time from arrival to completion. Waiting time is the part of it spent in the ready queue:

1. Turnaround = completion - arrival
2. Waiting = turnaround - burst

Three processes arrive together with bursts of 24, 3 and 3 milliseconds. First come, first served gives waiting times of 0, 24 and 27, an average of 17 milliseconds. Running the short ones first gives 6, 0 and 3, an average of 3 milliseconds.

## Deadlock

A deadlock is a set of processes each waiting for something held by another in the set, so none can go on. Four conditions must all hold: **mutual exclusion**, **hold and wait**, **no preemption** and **circular wait**. Breaking any one of them prevents deadlock.
''';
