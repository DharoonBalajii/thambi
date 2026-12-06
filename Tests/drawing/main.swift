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

// Six more models: pendulum, wave, gears, magnet, flower, lungs.
check("more models gated", TD.userAskedToDraw("show me a pendulum") && TD.userAskedToDraw("show me the lungs") && TD.userAskedToDraw("show me a bar magnet") && TD.userAskedToDraw("show me the parts of a flower"))
check("more models named", TD.modelNamed(in: "draw a simple pendulum") == "pendulum" && TD.modelNamed(in: "draw a transverse wave") == "transverse-wave" && TD.modelNamed(in: "draw two gears") == "gears" && TD.modelNamed(in: "draw the field lines of a bar magnet") == "bar-magnet" && TD.modelNamed(in: "label the parts of a flower") == "flower" && TD.modelNamed(in: "draw the human lungs") == "lungs")
check("sine wave stays a graph", TD.modelNamed(in: "draw a sine wave") == nil && TD.modelNamed(in: "plot y = sin x") == nil)
check("motor before magnet", TD.modelNamed(in: "draw a dc motor with its magnets") == "dc-motor")
check("more aliases", TD.modelEntry(for: "magnet")?.id == "bar-magnet" && TD.modelEntry(for: "lung")?.id == "lungs" && TD.modelEntry(for: "wave")?.id == "transverse-wave" && TD.modelEntry(for: "gear train")?.id == "gears")
if case .model(let m)? = TD.parse("type: model\nmodel: flower\nshow: the stamen, anthers, Ovary")?.content {
    check("flower parts matched", m.shownParts.map(\.name) == ["stamen", "anther", "ovary"])
} else { check("flower parts matched", false) }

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

// Molecules and lattices
func molDistance(_ a: ThambiMolecules.Atom, _ b: ThambiMolecules.Atom) -> Double { ((a.x-b.x)*(a.x-b.x)+(a.y-b.y)*(a.y-b.y)+(a.z-b.z)*(a.z-b.z)).squareRoot() }
func molAngle(_ a: ThambiMolecules.Atom, _ c: ThambiMolecules.Atom, _ b: ThambiMolecules.Atom) -> Double {
    let u = (a.x-c.x, a.y-c.y, a.z-c.z), v = (b.x-c.x, b.y-c.y, b.z-c.z)
    return acos((u.0*v.0+u.1*v.1+u.2*v.2)/(molDistance(a,c)*molDistance(b,c)))*180/Double.pi
}
for (name, angle) in [("H2O", 104.5), ("NH3", 106.7), ("CH4", 109.47), ("CO2", 180.0), ("BF3", 120.0), ("SO2", 119.0)] {
    let m = ThambiMolecules.molecule(named: name)!
    let c = name == "CO2" ? 1 : 0
    let outer = m.atoms.indices.filter { $0 != c }
    check("\(name) angle", abs(molAngle(m.atoms[outer[0]], m.atoms[c], m.atoms[outer[1]]) - angle) < 0.1)
}
let ch4 = ThambiMolecules.molecule(named: "methane")!
check("methane: every pair of hydrogens the same", { let d = [(1,2),(1,3),(1,4),(2,3),(2,4),(3,4)].map { molDistance(ch4.atoms[$0.0], ch4.atoms[$0.1]) }; return d.max()! - d.min()! < 0.001 }())
let ethaneCheck = ThambiMolecules.molecule(named: "ethane")!
check("ethane H-C-C angle", abs(molAngle(ethaneCheck.atoms[2], ethaneCheck.atoms[0], ethaneCheck.atoms[1]) - 109.5) < 0.1)
check("ethene H-C-H angle", { let m = ThambiMolecules.molecule(named: "C2H4")!; return abs(molAngle(m.atoms[2], m.atoms[0], m.atoms[3]) - 117) < 0.1 }())
check("benzene sides equal", { let m = ThambiMolecules.molecule(named: "benzene")!; return abs(molDistance(m.atoms[0], m.atoms[1]) - 1.39) < 0.01 && abs(molDistance(m.atoms[0], m.atoms[6]) - 1.09) < 0.01 }())
check("subscripts and words", ThambiMolecules.molecule(named: "H₂O")?.id == "h2o" && ThambiMolecules.molecule(named: "water molecule")?.id == "h2o" && ThambiMolecules.molecule(named: "unobtainium") == nil)
check("ids unique", Set(ThambiMolecules.molecules.map(\.id)).count == ThambiMolecules.molecules.count && Set(ThambiMolecules.lattices.map(\.id)).count == 7)
check("bonds name real atoms", ThambiMolecules.molecules.allSatisfy { m in m.bonds.allSatisfy { m.atoms.indices.contains($0.first) && m.atoms.indices.contains($0.second) } })
check("prompt names every molecule and lattice", ThambiMolecules.molecules.allSatisfy { TD.promptSection.lowercased().contains(" \($0.id)") } && ThambiMolecules.lattices.allSatisfy { TD.promptSection.contains($0.id) })
check("lattice counts", ["sc": 8, "bcc": 9, "fcc": 14, "diamond": 18, "nacl": 27, "cscl": 9, "hcp": 17].allSatisfy { ThambiMolecules.lattice(named: $0.key)?.atoms.count == $0.value })
check("lattice bonds", ThambiMolecules.lattice(named: "nacl")?.bonds.count == 54 && ThambiMolecules.lattice(named: "bcc")?.bonds.count == 8 && ThambiMolecules.lattice(named: "diamond")?.bonds.count == 16 && ThambiMolecules.lattice(named: "face-centred cubic")?.id == "fcc")
check("salt alternates", { let l = ThambiMolecules.lattice(named: "nacl")!; return l.atoms.filter { $0.symbol == "Cl" }.count + l.atoms.filter { $0.symbol == "Na" }.count == 27 && l.bonds.allSatisfy { l.atoms[$0.first].symbol != l.atoms[$0.second].symbol } }())
check("every one fits the limit", ThambiMolecules.molecules.allSatisfy { ThambiMolecules.items(for: $0).count <= TD.maximumSceneItems } && ThambiMolecules.lattices.allSatisfy { ThambiMolecules.items(for: $0).count <= TD.maximumSceneItems })
check("molecule line parsed", { let d = TD.parse("type: scene3d\nmolecule: CH4"); if case .scene(let s)? = d?.content { return s.items.count == 9 && d?.title.hasPrefix("Methane") == true }; return false }())
check("lattice line parsed without a type", { if case .scene(let s)? = TD.parse("lattice: bcc")?.content { return s.items.count == 12 + 8 + 9 }; return false }())
check("unknown molecule draws nothing", TD.parse("type: scene3d\nmolecule: zzz") == nil)
check("eye and transformer named", TD.modelNamed(in: "show me the human eye") == "eye" && TD.modelNamed(in: "draw a step-down transformer") == "transformer" && TD.modelNamed(in: "draw the transformer model in ai") == nil)

print(failures == 0 ? "ALL PASSED" : "\(failures) FAILED")
exit(failures == 0 ? 0 : 1)
