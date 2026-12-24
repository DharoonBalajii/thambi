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
  $src/ThambiModelRouter.swift $src/OpenDocumentReader.swift $src/StudyLibrary.swift $src/ThambiUsage.swift $src/DictationCleanup.swift $src/ThambiCloud.swift $src/ThambiFeatures.swift $src/ScreenSketch.swift $src/PocketVoice.swift $src/ThambiCrashScrub.swift $src/ThambiFiles.swift $src/ThambiPhone.swift $src/DictationTextInserter.swift $src/ScreenEye.swift $src/ScreenEyeControl.swift $src/ThambiKeychain.swift $src/NetworkDoor.swift $src/NetworkGate.swift $src/PrivateMode.swift $OUT/ScreenPrivacyRules.swift $src/MarkMotion.swift $src/MarkOptions.swift $src/MarkPalette.swift $src/SketchShapes.swift $src/SpeechTimedTags.swift
{ echo 'import Foundation'; sed -n '/^nonisolated enum StudyReminderPlan/,/^}/p' $src/StudyReminder.swift; } > $OUT/StudyReminderPlan.swift
{ echo 'import Foundation'; sed -n '/^nonisolated struct SavedConversation/,/^@MainActor/p' $src/StudyConversations.swift | sed '$d'; } > $OUT/StudyConversationRules.swift
swiftc -o $OUT/study Tests/study/main.swift $src/StudyAnswerFormat.swift $src/StudyPractice.swift $src/StudyPlanner.swift $src/StudyLanguage.swift $src/StudySocial.swift $src/StudyLibrary.swift $src/StudyInsights.swift $src/StudyPageReading.swift $src/LectureText.swift $src/StudyMath.swift $src/StudyPalette.swift $src/LocalAnswerRules.swift $src/DictationCleanup.swift $src/StudySkills.swift $src/NoteBlocks.swift $src/ThambiFeatures.swift $src/ThambiCloud.swift $src/OnlineChat.swift $OUT/StudyConversationRules.swift $OUT/StudyReminderPlan.swift
swiftc -o $OUT/door Tests/door/main.swift $src/MarkOptions.swift $src/NetworkDoor.swift $src/NetworkGate.swift $src/PrivateMode.swift $src/PrivateModeControl.swift $src/CloudFolder.swift $src/HearingOnDevice.swift \
  $src/PocketVoice.swift $src/ThambiCloud.swift $src/ThambiSettings.swift $src/ThambiFeatures.swift $src/ComputerControl.swift $src/DictationCleanup.swift $src/StudyLibrary.swift
swiftc -o $OUT/sync Tests/sync/main.swift $src/SyncFormat.swift $src/SyncPlanner.swift $src/StudyPractice.swift $src/StudyPlanner.swift $src/StudyLibrary.swift $src/ThambiFeatures.swift
swiftc -o $OUT/marks Tests/marks/main.swift Tests/marks/table.swift Tests/marks/painting.swift $src/MarkPainting.swift $src/MarkGuide.swift $src/SpeechTimedTags.swift $src/MarkOptions.swift $src/MarkMotion.swift $src/MarkPalette.swift $src/MarkShape.swift \
  $src/ScreenMark.swift $src/MarkPersistence.swift $src/MarkSnapping.swift $src/SketchShapes.swift $src/ScreenSketch.swift $src/ScreenBrightness.swift $src/ScreenBusynessMap.swift
result=0
for suite in library drawing core study door sync marks; do
  echo "== $suite"; $OUT/$suite || result=1
done
rm -rf $OUT
exit $result
