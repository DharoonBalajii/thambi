#!/bin/zsh
# How well Thambi finds the right passage in the library: 60 questions about made-up lecture notes
# (Tests/fixtures/search/library.json), by words alone and by words and meaning together, as the Mac
# app searches. Free: nothing leaves this Mac. The word search is also a test (scripts/run-tests.sh);
# the meaning search needs macOS's own language model, which not every machine that runs tests has.
set -e
cd "$(dirname "$0")/.."
OUT=$(mktemp -d)
trap 'rm -rf "$OUT"' EXIT
src=leanring-buddy
{ print 'import Foundation\nimport NaturalLanguage'; sed -n '/^nonisolated enum StudyMeaning {/,/^}/p' $src/StudyLibraryStore.swift; } > $OUT/StudyMeaning.swift
cat > $OUT/main.swift <<'SWIFT'
import Foundation

func check(_ ok: Bool, _ name: String) { if !ok { print("Not as expected:", name) } }

func show(_ title: String, _ results: [SearchQuality.Result]) {
    print("\n\(title)\n  \(SearchQuality.summary(results))")
    for result in results where result.place != 0 && !result.question.expect.isEmpty {
        print("  not first: \"\(result.question.ask)\" wants \(result.question.expect.joined(separator: " or ")), found \(result.found.isEmpty ? "nothing" : result.found.joined(separator: ", "))")
    }
    for result in results where result.question.expect.isEmpty && result.isSent {
        print("  not in the notes, but passages would be sent: \"\(result.question.ask)\" (\(result.found.joined(separator: ", ")))")
    }
}

guard let words = SearchQuality() else { print("Tests/fixtures/search/library.json can't be read."); exit(1) }
show("Words alone (Windows, and a Mac without the language model)", words.results())
if StudyMeaning.vectors(for: ["test"]).first?.isEmpty == false, let both = SearchQuality(meaning: StudyMeaning.vectors(for:)) {
    show("Words and meaning (the Mac app)", both.results { StudyMeaning.vectors(for: [$0]).first ?? [] })
} else {
    print("\nThis Mac has no English language model, so the app searches by words alone here.")
}
SWIFT
swiftc -o $OUT/search-quality $OUT/main.swift $OUT/StudyMeaning.swift Tests/library/search.swift $src/StudyLibrary.swift $src/ThambiFeatures.swift
$OUT/search-quality
