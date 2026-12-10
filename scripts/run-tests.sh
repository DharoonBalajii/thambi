#!/bin/zsh
# Compiles and runs Thambi's unit tests for the pure rules (no Xcode, no network, no cost).
set -e
cd "$(dirname "$0")/.."
OUT=$(mktemp -d)
src=leanring-buddy
swiftc -o $OUT/library Tests/library/main.swift $src/StudyLibrary.swift $src/ThambiFeatures.swift
swiftc -o $OUT/drawing Tests/drawing/main.swift $src/ThambiDrawing.swift $src/ThambiMolecules.swift $src/SpeechTimedTags.swift
# Rules that sit in files which also talk to the system: only the rules are compiled and tested.
{ echo 'import Foundation'; sed -n '/^nonisolated enum ScreenPrivacy {/,/^}/p' $src/ScreenPrivacy.swift; } > $OUT/ScreenPrivacyRules.swift
swiftc -o $OUT/core Tests/core/main.swift $src/ThambiMemory.swift $src/ThambiDictionary.swift $src/ComputerControl.swift \
  $src/NotesMarkdown.swift $src/SpeechAcronymSpeller.swift $src/SpeechSentenceSplitter.swift $src/ThambiSettings.swift \
  $src/ThambiModelRouter.swift $src/OpenDocumentReader.swift $src/StudyLibrary.swift $src/ThambiUsage.swift $src/DictationCleanup.swift $src/ThambiCloud.swift $src/ThambiFeatures.swift $src/ScreenSketch.swift $src/PocketVoice.swift $src/ThambiCrashScrub.swift $src/ThambiFiles.swift $src/ThambiPhone.swift $OUT/ScreenPrivacyRules.swift
{ echo 'import Foundation'; sed -n '/^nonisolated enum StudyReminderPlan/,/^}/p' $src/StudyReminder.swift; } > $OUT/StudyReminderPlan.swift
{ echo 'import Foundation'; sed -n '/^nonisolated struct SavedConversation/,/^@MainActor/p' $src/StudyConversations.swift | sed '$d'; } > $OUT/StudyConversationRules.swift
swiftc -o $OUT/study Tests/study/main.swift $src/StudyAnswerFormat.swift $src/StudyPractice.swift $src/StudyPlanner.swift $src/StudyLanguage.swift $src/StudySocial.swift $src/StudyLibrary.swift $src/StudyInsights.swift $src/StudyPageReading.swift $src/LectureText.swift $src/StudyMath.swift $src/StudyPalette.swift $src/LocalAnswerRules.swift $src/DictationCleanup.swift $src/StudySkills.swift $src/NoteBlocks.swift $src/ThambiFeatures.swift $src/ThambiCloud.swift $src/OnlineChat.swift $OUT/StudyConversationRules.swift $OUT/StudyReminderPlan.swift
result=0
for suite in library drawing core study; do
  echo "== $suite"; $OUT/$suite || result=1
done
rm -rf $OUT
exit $result
