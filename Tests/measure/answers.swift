import Foundation

/// The fifty questions and how their answers are judged (scripts/answer-quality.sh). No question is
/// asked here: that costs money.
func checkAnswerJudge() {
    typealias J = AnswerJudge
    func reads(_ text: String, _ expected: String) { check(J.words(text).joined(separator: " ") == expected, "\"\(text)\" reads \(J.words(text))") }
    reads("It isn't the SYN-ACK.", "it is not the syn ack")
    reads("That's sixty-four point four, or 64.4.", "that 64.4 or 64.4")
    reads("one hundred and twenty", "120")
    reads("one thousand and fifty rupees, so ₹1,050", "1050 rupees so 1050")
    reads("one hundred and one and two", "101 and 2")
    reads("two hundred metres and four seconds", "200 metres and 4 seconds")
    reads("twenty one, two, three", "21 2 3")
    reads("the hundred marks", "the hundred marks")
    reads("zero to ten", "0 to 10")
    reads("CO2 at 5.", "co2 at 5")
    reads("it can’t and won't", "it can not and will not")
    reads("", "")
    check(J.contains("multipl*", in: ["you", "multiply", "it"]) && !J.contains("multiply", in: ["multiplying"]), "a star is any ending")
    check(J.contains("syn ack", in: ["a", "syn", "ack"]) && !J.contains("syn ack", in: ["syn", "then", "ack"]) && !J.contains("a b", in: ["a"]), "words in a row")
    check(!J.contains("2", in: ["200"]), "2 is not 200")

    check(J.distance([], to: [[0, 0, 10, 10]]) == nil && J.distance([.init(x: 5, y: 5)], to: []) == nil, "nothing pointed at")
    check(J.distance([.init(x: 5, y: 10)], to: [[0, 0, 10, 10]]) == 0, "the edge is inside")
    check(J.distance([.init(x: 13, y: 14)], to: [[0, 0, 10, 10]]) == 5, "straight to the corner")
    check(J.distance([.init(x: 500, y: 0), .init(x: 12, y: 5)], to: [[900, 900, 5, 5], [0, 0, 10, 10]]) == 2, "the nearest spot and the nearest place count")

    // What it may cost.
    let cost = J.Cost(instructionCharacters: 16_000, pictureWidth: 1152, pictureHeight: 720)
    check(cost.instructions == 4001 && cost.picture == 42 * 26, "tokens from sizes (\(cost.instructions), \(cost.picture))")
    check(cost.worstRupees > 5 * cost.usualRupees(questions: 50) / 50, "the worst case is far above the usual one")
    check(cost.usualRupees(questions: 0) == 0 && (0.5...3).contains(cost.usualRupees(questions: 50)), "fifty questions usually fit the limit (\(cost.usualRupees(questions: 50)))")
    check(J.mayAsk(spent: 2, worst: 1, limit: 3) && !J.mayAsk(spent: 2.01, worst: 1, limit: 3), "stops before the limit, not after it")

    // The questions themselves.
    struct File: Decodable { var questions: [AnswerQuestion] }
    guard let data = FileManager.default.contents(atPath: "Tests/fixtures/answers/questions.json"), let questions = try? JSONDecoder().decode(File.self, from: data).questions,
          let places = jsonObject("Tests/fixtures/answers/places.json") as? [String: [String: [Int]]] else { return check(false, "the fifty questions can be read") }
    check(questions.map(\.id) == Array(1...50), "fifty questions, numbered")
    check(questions.filter { $0.point != nil }.count == 25, "25 of them have a place to point at")
    check(places.count == 12 && Set(questions.map(\.picture)) == Set(places.keys), "every picture is asked about")
    for question in questions {
        check((2...4).contains(question.must.count) && question.must.allSatisfy { !$0.isEmpty }, "question \(question.id) has two to four facts")
        check((question.point ?? []).allSatisfy { places[question.picture]?[$0] != nil }, "question \(question.id) points at a known place")
        for wording in question.must.flatMap({ $0 }) + (question.mustNot ?? []) {
            // Written the way an answer is read, or it would never be found.
            check(wording.split(separator: " ").allSatisfy { part in
                let bare = part.hasSuffix("*") ? String(part.dropLast()) : String(part)
                return !bare.isEmpty && J.words(bare) == [bare]
            }, "question \(question.id): \"\(wording)\" can be found")
        }
        check(!J.verdict(question, answer: question.ask).isRight, "question \(question.id) is not answered by itself")
    }
    for (picture, rectangles) in places {
        check(FileManager.default.fileExists(atPath: "Tests/fixtures/answers/\(picture).jpg"), "\(picture).jpg is there")
        check(rectangles.values.allSatisfy { $0.count == 4 && $0[0] >= 0 && $0[1] >= 0 && $0[2] > 0 && $0[3] > 0 && $0[0] + $0[2] <= 1152 && $0[1] + $0[3] <= 720 }, "\(picture): places inside the picture")
    }

    // Answers as Thambi speaks them.
    func judge(_ id: Int, _ answer: String) -> J.Verdict { J.verdict(questions[id - 1], answer: answer) }
    for (id, answer) in [
        (2, "the server sends back a SYN-ACK. it carries its own sequence number, three hundred, and says ack one hundred and one."),
        (11, "your loop goes one step too far. range is the length of marks plus one, so the last index doesn't exist."),
        (13, "it'll print sixty-four, because the four marks add up to two hundred and fifty six."),
        (18, "it should be one hundred and twenty. that's five times four times three times two."),
        (22, "you'd pay one thousand and fifty rupees, since the late fee of two hundred gets added."),
        (25, "it speeds up from zero to twenty metres per second in four seconds, so the acceleration is five metres per second squared."),
        (31, "the average is sixty-four point four."),
        (33, "no, it isn't. the student name depends only on the student id, which is part of the key."),
        (38, "it's on the eighth of april, from two to five in the afternoon, in hall A 101."),
        (42, "yes, the power formula is off. power is voltage times current."),
        (45, "it uses thirty-six watts."),
        (47, "it's two ohms. in parallel you divide the product by the sum."),
        (48, "R1 does. it has less resistance, so three amps go through it."),
    ] { check(judge(id, answer).isRight, "right answer to \(id) is seen as right: \(judge(id, answer))") }
    for (id, answer) in [
        (2, "the server sends back an ACK."), (7, "at the transport layer the unit is called a packet, not a segment."), (13, "it prints fifty-one."),
        (18, "it should be one hundred and twenty five."), (27, "it goes twenty metres."), (33, "yes it is, every column depends on the student name part."), (46, "they are in series, so the same current flows through each."),
    ] { check(!judge(id, answer).isRight, "wrong answer to \(id) is seen as wrong") }
    check(judge(18, "the answer is 24") == .init(missing: ["120", "5"], wrong: []), "what is missing is named")

    // The table and the sums.
    func answer(_ id: Int, _ text: String, _ spots: [J.Spot] = [], rupees: Double = 0.02) -> J.Answer {
        J.Answer(id: id, text: text, spoken: text, spots: spots, fresh: 1100, cached: 4000, written: 0, output: 60, rupees: rupees, firstTextSeconds: 0.9, seconds: 1.8, model: nil)
    }
    let ack = places["slide-handshake"]!["syn-ack"]!
    let answers = [2: answer(2, "the SYN-ACK with sequence number 300", [.init(x: Double(ack[0] + 5), y: Double(ack[1] + 5))]), 3: answer(3, "no idea", [.init(x: 0, y: 0)]), 18: answer(18, "24", rupees: 0.05)]
    let sums = J.sums(questions, answers, places: places)
    check(sums.asked == 3 && sums.right == 1 && sums.toPoint == 2 && sums.inside == 1 && abs(sums.rupees - 0.09) < 1e-9 && sums.fresh == 3300, "sums")
    check(sums.line == "Right: 1 of 3. Pointed right: 1 of 2. ₹0.090 in all, ₹0.030 a question, ₹0.090 for each right answer.", sums.line)
    check(J.sums(questions, answers, places: places, byHand: [18: true, 2: false]).right == 1 && J.sums(questions, answers, places: places, byHand: [18: true]).right == 2, "a person's word counts more")
    let table = J.table(questions, answers, places: places, byHand: [18: true])
    check(table.contains("| 2 | what does the server send back | yes | inside | 1100 | 4000 | 0 | 60 | ₹0.020 | 0.9 s | 1.8 s |") && table.contains("| yes (by hand) |") && table.contains("px off"), "the table")
    let wrong = J.wrongOnes(questions, answers)
    check(wrong.contains("3. which message comes last") && wrong.contains("Missing: 120") && !wrong.contains("what does the server send back"), "wrong ones are shown in full")
    check(J.Sums().line == "Nothing asked yet.", "an empty run")
}
