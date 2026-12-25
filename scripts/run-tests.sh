#!/bin/zsh
# Compiles and runs Thambi's unit tests for the pure rules (no Xcode, no network, no cost).
set -e
cd "$(dirname "$0")/.."
OUT=$(mktemp -d)
src=leanring-buddy
swiftc -o $OUT/library Tests/library/main.swift Tests/library/search.swift $src/StudyLibrary.swift $src/ThambiFeatures.swift
swiftc -o $OUT/drawing Tests/drawing/main.swift $src/ThambiDrawing.swift $src/ThambiMolecules.swift $src/SpeechTimedTags.swift
# Rules that sit in files which also talk to the system: only the rules are compiled and tested.
{ echo 'import CoreGraphics'; echo 'import Foundation'; sed -n '/^nonisolated enum ScreenPrivacy {/,/^}/p' $src/ScreenPrivacy.swift; } > $OUT/ScreenPrivacyRules.swift
swiftc -o $OUT/core Tests/core/main.swift Tests/core/ask.swift Tests/core/local.swift $src/LocalReply.swift $src/LocalSum.swift $src/SpokenAnswerMemory.swift $src/AskCost.swift $src/AnswerOpening.swift $src/AnthropicRequest.swift $src/ThambiMemory.swift $src/ThambiDictionary.swift $src/ComputerControl.swift \
  $src/NotesMarkdown.swift $src/SpeechAcronymSpeller.swift $src/SpeechSentenceSplitter.swift $src/ThambiSettings.swift \
  $src/ThambiModelRouter.swift $src/OpenDocumentReader.swift $src/StudyLibrary.swift $src/ThambiUsage.swift $src/DictationCleanup.swift $src/ThambiCloud.swift $src/ThambiFeatures.swift $src/ScreenSketch.swift $src/PocketVoice.swift $src/IdleModelRule.swift $src/ThambiCrashScrub.swift $src/ThambiFiles.swift $src/ThambiShutdown.swift $src/ThambiPhone.swift $src/DictationTextInserter.swift $src/ScreenEye.swift $src/ScreenEyeControl.swift $src/ThambiKeychain.swift $src/NetworkDoor.swift $src/NetworkGate.swift $src/PrivateMode.swift $OUT/ScreenPrivacyRules.swift $src/MarkMotion.swift $src/MarkOptions.swift $src/MarkPalette.swift $src/SketchShapes.swift $src/SpeechTimedTags.swift
{ echo 'import Foundation'; sed -n '/^nonisolated enum StudyReminderPlan/,/^}/p' $src/StudyReminder.swift; } > $OUT/StudyReminderPlan.swift
{ echo 'import Foundation'; sed -n '/^nonisolated struct SavedConversation/,/^@MainActor/p' $src/StudyConversations.swift | sed '$d'; } > $OUT/StudyConversationRules.swift
swiftc -o $OUT/study Tests/study/main.swift Tests/study/earlier.swift $src/EarlierAnswer.swift $src/LocalReply.swift $src/LocalSum.swift $src/StudyAnswerFormat.swift $src/StudyPractice.swift $src/StudyPlanner.swift $src/StudyLanguage.swift $src/StudySocial.swift $src/StudyLibrary.swift $src/StudyInsights.swift $src/StudyPageReading.swift $src/LectureText.swift $src/StudyMath.swift $src/NotesMarkdown.swift $src/AnswerParts.swift $src/StreamGathering.swift $src/StudyPalette.swift $src/CardExport.swift $src/NotePDF.swift $src/ConceptMap.swift $src/StudyRevision.swift $src/ThambiDrawing.swift $src/ThambiMolecules.swift $src/SpeechTimedTags.swift $src/SpeechSentenceSplitter.swift $src/LocalAnswerRules.swift $src/DictationCleanup.swift $src/StudySkills.swift $src/NoteBlocks.swift $src/ThambiFeatures.swift $src/ThambiCloud.swift $src/OnlineChat.swift $OUT/StudyConversationRules.swift $OUT/StudyReminderPlan.swift
swiftc -o $OUT/door Tests/door/main.swift $src/MarkOptions.swift $src/NetworkDoor.swift $src/NetworkGate.swift $src/PrivateMode.swift $src/PrivateModeControl.swift $src/CloudFolder.swift $src/HearingOnDevice.swift \
  $src/PocketVoice.swift $src/IdleModelRule.swift $src/ThambiCloud.swift $src/ThambiSettings.swift $src/ThambiFeatures.swift $src/ComputerControl.swift $src/DictationCleanup.swift $src/StudyLibrary.swift
swiftc -o $OUT/sync Tests/sync/main.swift Tests/sync/PhoneSyncTests.swift $src/SyncFormat.swift $src/SyncPlanner.swift $src/StudyPractice.swift $src/StudyPlanner.swift $src/StudyLibrary.swift $src/ThambiFeatures.swift \
  $src/PhoneSyncRules.swift $src/PhoneSync.swift $src/PhoneSyncCloud.swift $src/PhoneSyncNotes.swift $src/PhoneSyncScan.swift $src/ThambiFiles.swift $src/NetworkDoor.swift $src/NetworkGate.swift \
  $src/PrivateMode.swift $src/PocketVoice.swift $src/IdleModelRule.swift $src/ThambiCloud.swift $src/ThambiSettings.swift $src/MarkOptions.swift $src/ComputerControl.swift $src/DictationCleanup.swift
# The real library store with real files in a temporary folder (DEBUG lets it have another folder).
swiftc -D DEBUG -o $OUT/notes Tests/notes/main.swift $src/WindowTyping.swift $src/StudyLibraryStore.swift $src/StudyLibrary.swift $src/StudyPageReading.swift $src/ThambiFiles.swift $src/SyncFormat.swift \
  $src/StudyPractice.swift $src/StudyPlanner.swift $src/StudyLanguage.swift $src/StudyAnswerFormat.swift $src/ThambiFeatures.swift \
  $src/HiddenText.swift $src/PDFPageText.swift $src/MarkPalette.swift $src/MarkMotion.swift $src/MarkOptions.swift $src/SpeechTimedTags.swift
{ echo 'import AppKit'; sed -n '/^enum BuddyPushToTalkShortcut {/,/^}/p' $src/BuddyDictationManager.swift; } > $OUT/BuddyPushToTalkShortcut.swift
swiftc -o $OUT/marks Tests/marks/main.swift Tests/marks/table.swift Tests/marks/painting.swift Tests/marks/keys.swift $OUT/BuddyPushToTalkShortcut.swift $src/MarkPainting.swift $src/MarkGuide.swift $src/SpeechTimedTags.swift $src/MarkOptions.swift $src/MarkMotion.swift $src/MarkPalette.swift $src/MarkShape.swift \
  $src/ScreenMark.swift $src/MarkPersistence.swift $src/MarkSnapping.swift $src/SketchShapes.swift $src/ScreenSketch.swift $src/ScreenBrightness.swift $src/ScreenBusynessMap.swift
swiftc -o $OUT/sealed Tests/sealed/main.swift $src/SealedFile.swift $src/SealedFiles.swift $src/ThambiFiles.swift $src/KeptConversationsNotice.swift
swiftc -o $OUT/hidden Tests/hidden/main.swift $src/HiddenText.swift $src/PDFPageText.swift $src/MarkPalette.swift $src/MarkMotion.swift $src/MarkOptions.swift $src/SpeechTimedTags.swift
swiftc -o $OUT/measure Tests/measure/main.swift Tests/measure/timing.swift Tests/measure/answers.swift \
  $src/TimingLog.swift $src/StudyAnswerFormat.swift scripts/answer-quality/AnswerJudge.swift
result=0
for suite in library drawing core study door sync notes marks measure sealed hidden; do
  echo "== $suite"; $OUT/$suite || result=1
done
# The cost table is a Node script (scripts/cost-per-student.mjs); without Node it is left out.
if command -v node >/dev/null; then echo "== cost"; node --test Tests/measure/cost.test.mjs || result=1; else echo "== cost: skipped, Node is not installed"; fi
rm -rf $OUT
exit $result
