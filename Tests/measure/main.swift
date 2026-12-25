import Foundation
var failures = 0, passes = 0
func check(_ ok: Bool, _ name: String) { if ok { passes += 1 } else { failures += 1; print("FAIL:", name) } }

/// A table of the repository. The tests run from its root; one that is missing fails what needs it.
func jsonObject(_ path: String) -> [String: Any] {
    guard let data = FileManager.default.contents(atPath: path), let object = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
        check(false, "\(path) can be read")
        return [:]
    }
    return object
}

checkTimings()
checkAnswerJudge()

print(failures == 0 ? "ALL \(passes) PASSED" : "\(failures) FAILED, \(passes) passed")
exit(failures == 0 ? 0 : 1)
