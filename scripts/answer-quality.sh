#!/bin/zsh
# Fifty questions about made-up screens, asked the way Thambi asks them, to judge every change that
# touches how good an answer is or what it costs.
#
#   scripts/answer-quality.sh                           says what a run would cost; sends nothing
#   scripts/answer-quality.sh --ask-for-real --first 25 asks the first 25, after you type "yes"
#   scripts/answer-quality.sh --ask-for-real            asks what is left, today or tomorrow
#   scripts/answer-quality.sh --right 12,31             these were right after all (or --wrong 7)
#   --limit 5    stop before 5 rupees can be passed (3 when left out)
#   --again      ask everything again although nothing has changed
#
# FOR THE OWNER ONLY: it asks the real Thambi server with your own access token, which costs money
# and counts against your questions and pictures of the day. macOS asks whether "answer-quality" may
# read the token from the Keychain: "Allow", not "Always Allow".
#
# It compiles the app's own instructions, request code and prices into a small tool, so a change in
# the app is measured by itself. The answers stay in answer-quality/ (never committed). After a
# change to the app's request a new run starts there, and the table lists the runs before it.
set -e
cd "$(dirname "$0")/.."
src=leanring-buddy
OUT=$(mktemp -d)
# The app's code notes how many questions are left in the settings of whoever runs it: here the
# tool's own, which nobody needs again.
trap 'rm -rf "$OUT"; defaults delete answer-quality 2>/dev/null || true; rm -f ~/Library/Preferences/answer-quality.plist' EXIT

# The parts of bigger files that matter here, as they are in the app.
{
  print 'import Foundation\nextension CompanionManager {'
  sed -n '/^    static let companionVoiceResponseSystemPrompt = """$/,/^    """$/p' $src/CompanionManager+Answers.swift
  for part in 'struct PointTarget' 'struct SpeechSegment' 'struct PointingParseResult' 'static func parsePointingCoordinates(from'; do
    sed -n "/^    $part/,/^    }\$/p" $src/CompanionManager+Pointing.swift
  done
  sed -n '/^    static let maximumPointTargetsPerAnswer/p' $src/CompanionManager+Pointing.swift
  print '}'
} > $OUT/AppParts.swift
# What the tool leaves out: it is no app, and its questions are not the student's.
cat > $OUT/LeftOut.swift <<'SWIFT'
import Foundation
enum CompanionManager {}
nonisolated enum ThambiUsageLog { static func record(_ event: ThambiUsage.Event) {} }
nonisolated enum ThambiTestRun { static let isActive = false }
SWIFT

# The tool puts the first two pieces of the instructions together itself. When the app does it
# another way, the tool has to follow, or it would measure something else.
if ! tr -d ' \n' < $src/CompanionManager+Answers.swift | grep -q 'companionVoiceResponseSystemPrompt+SpeechTimedTags.markPromptSection'; then
  print "The app puts its instructions together in another way now (CompanionManager+Answers.swift)."
  print "Change \"instructions\" in scripts/answer-quality/main.swift to match, and this check with it."
  exit 1
fi

files=($src/{ClaudeAPI,AnthropicRequest,AskCost}.swift)
sent=($OUT/AppParts.swift $src/SpeechTimedTags.swift $files)
files+=($src/{ThambiCloud,ThambiModelRouter,ThambiKeychain,ThambiUsage,NetworkDoor,NetworkGate,PrivateMode,ScreenEye,SpeechTimedTags,SpeechSentenceSplitter,StudyAnswerFormat}.swift)
# What those lean on.
files+=($src/{ThambiSettings,ThambiFeatures,MarkOptions,ComputerControl,DictationCleanup,StudyLibrary}.swift)
swiftc $=THAMBI_ANSWERS_FLAGS -o $OUT/answer-quality scripts/answer-quality/{main,AnswerJudge}.swift $OUT/AppParts.swift $OUT/LeftOut.swift $files

# What is asked, in one short mark: the app's files, the questions (without how they are judged) and the pictures.
questions=$(/usr/bin/python3 -I -c 'import json; print([[q["id"], q["picture"], q["ask"]] for q in json.load(open("Tests/fixtures/answers/questions.json"))["questions"]])')
export THAMBI_ANSWERS_MARK=$({ cat $sent Tests/fixtures/answers/*.jpg; print -r -- "$questions"; } | shasum -a 256 | cut -c1-8)
export THAMBI_ANSWERS_FOLDER=${THAMBI_ANSWERS_FOLDER:-$PWD/answer-quality}
$OUT/answer-quality "$@"
