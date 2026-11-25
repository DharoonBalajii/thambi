import Foundation
var failures = 0
func check(_ name: String, _ ok: Bool) { if !ok { failures += 1; print("FAIL:", name) } else { print("ok:", name) } }
typealias TD = ThambiDrawing
typealias TT = SpeechTimedTags
check("draw gate", TD.userAskedToDraw("draw the TCP handshake") && TD.userAskedToDraw("show me the heart") && TD.userAskedToDraw("show me a 3D model of an engine") && !TD.userAskedToDraw("explain this diagram") && !TD.userAskedToDraw("open calculator"))
check("model named", TD.modelNamed(in: "show me the human heart") == "heart" && TD.modelNamed(in: "how does a piston move") == "engine" && TD.modelNamed(in: "draw the double helix") == "dna" && TD.modelNamed(in: "draw a flowchart") == nil)
check("model parse", { if case .model(let m)? = TD.parse("type: model\nmodel: heart\nshow: left ventricle, aorta")?.content { return m.id == "heart" && m.shownParts.count == 2 }; return false }())
check("model fallback parse", TD.parse("type: model\nmodel: engine") != nil && TD.parse("type: model\nmodel: banana") == nil)
check("steps counted", TD.parse("type: sequence\nactor c \"C\"\nactor s \"S\"\nstep\nmsg c -> s \"a\"\nstep\nmsg s -> c \"b\"")?.stepCount == 3)
check("reasoning stripped", TT.withoutLeakedReasoning("here it is. <reasoning>secret stuff that never ends") == "here it is." && TT.withoutLeakedReasoning("a <thinking>x</thinking> b").contains("x") == false && TT.withoutLeakedReasoning("plain") == "plain")
check("mark gate", TT.userAskedToMark("highlight the important line") && TT.userAskedToMark("circle the bug") && !TT.userAskedToMark("explain this slide"))
let ex = TT.extract(from: "first. [STEP] the loop. [MARK:box:10,20,300,80:loop body] done.")
check("timed tags", ex.events.count == 2 && ex.events[0] == .revealStep && !TT.stripped(ex.text).contains("[") && TT.split(ex.text).count == 3)
check("formula", TD.Formula("2x + 3")?.value(x: 2) == 7 && TD.Formula("system(1)") == nil)

// New ready-made models: the gate, the names, and the catalogue in the prompt.
check("new models gated", TD.userAskedToDraw("show me a neuron") && TD.userAskedToDraw("show me the layers of the earth") && TD.userAskedToDraw("show me the phases of the moon") && TD.userAskedToDraw("show me an electric motor") && TD.userAskedToDraw("show me a plant cell") && !TD.userAskedToDraw("show me the cell A1"))
check("new models named", TD.modelNamed(in: "draw a nerve cell") == "neuron" && TD.modelNamed(in: "draw a plant cell") == "plant-cell" && TD.modelNamed(in: "draw the earth's layers") == "earth-layers" && TD.modelNamed(in: "draw the phases of the moon") == "earth-moon" && TD.modelNamed(in: "draw a dc motor") == "dc-motor" && TD.modelNamed(in: "draw an animal cell") == "cell" && TD.modelNamed(in: "draw the motor neuron") == "neuron")
check("prompt lists every model and part", TD.modelCatalogue.allSatisfy { entry in TD.promptSection.contains("\(entry.id): \(entry.parts.joined(separator: ", "))") })
check("catalogue ids unique", Set(TD.modelCatalogue.map(\.id)).count == TD.modelCatalogue.count)
check("prompt is stable", TD.promptSection == TD.promptSection && TD.promptSection.hasPrefix("drawing:"))
check("aliases", TD.modelEntry(for: "Nerve cell")?.id == "neuron" && TD.modelEntry(for: "moon")?.id == "earth-moon" && TD.modelEntry(for: "electric_motor")?.id == "dc-motor" && TD.modelEntry(for: "layers of the earth")?.id == "earth-layers")
if case .model(let m)? = TD.parse("type: model\nmodel: neuron\nshow: the axon, myelin, Node of Ranvier\nstep\nshow: nerve impulse")?.content {
    check("neuron parts matched", m.shownParts.map(\.name) == ["axon", "myelin sheath", "nodes of ranvier", "nerve impulse"] && m.shownParts.last?.step == 1)
} else { check("neuron parts matched", false) }
if case .model(let m)? = TD.parse("type: model\nmodel: earth-moon\nshow: earth's axis, moon's orbit")?.content {
    check("apostrophe parts", m.shownParts.map(\.name) == ["earth's axis", "moon's orbit"])
} else { check("apostrophe parts", false) }

// 3D motions: worked out into numbers here, never run as anything.
let spinning = TD.parse("""
type: scene3d
spin top x seconds 4
sphere top at 1,0,0 r 0.5 amber
sphere sun at 0,0,0 r 0.6
sphere p at 2,0,0 r 0.2
orbit p around sun seconds 500
pulse sun
move nobody to 1,1,1
cone k from 0,0,0 to 0,1,0 r 0.4
ring o at 0,0,0 r 2
move k to 0,2,0
spin top
""")
if case .scene(let scene)? = spinning?.content {
    check("cone and ring parsed", scene.items.contains(.cone(from: .zero, to: TD.Vector3(x: 0, y: 1, z: 0), radius: 0.4, color: .red, label: "")) && scene.items.contains(.ring(center: .zero, radius: 2, color: .grey, label: "")))
    check("motions resolved", scene.motions.map(\.kind) == [.spin, .orbit, .pulse, .move])
    check("motion declared before shape", scene.motions.first?.itemIndex == 0 && scene.motions.first?.axis == .x && scene.motions.first?.seconds == 4)
    check("orbit point and clamp", scene.motions[1].point == .zero && scene.motions[1].center == TD.Vector3(x: 2, y: 0, z: 0) && scene.motions[1].seconds == 60)
    check("move target", scene.motions[3].point == TD.Vector3(x: 0, y: 2, z: 0) && scene.motions[3].center == TD.Vector3(x: 0, y: 0.5, z: 0))
    check("one motion per shape, unknown dropped", scene.motions.count == 4)
} else { check("scene with motions parsed", false) }
let manyMotions = "type: scene3d\n" + (0..<20).map { "sphere s\($0) at \($0 % 5),0,0 r 0.1\nspin s\($0)" }.joined(separator: "\n")
if case .scene(let scene)? = TD.parse(manyMotions)?.content {
    check("motions capped", scene.motions.count == TD.maximumSceneMotions)
} else { check("motions capped", false) }
check("motion lines open no step", TD.parse("type: scene3d\nsphere a at 0,0,0\nstep\nspin a\nstep\nsphere b at 1,0,0")?.stepCount == 2)
check("orbit about itself refused", { if case .scene(let s)? = TD.parse("type: scene3d\nsphere a at 0,0,0\norbit a around a")?.content { return s.motions.isEmpty }; return false }())
check("nan seconds ignored", { if case .scene(let s)? = TD.parse("type: scene3d\nsphere a at 0,0,0\nspin a seconds nan")?.content { return s.motions.first?.seconds == 6 }; return false }())

print(failures == 0 ? "ALL PASSED" : "\(failures) FAILED")
exit(failures == 0 ? 0 : 1)
