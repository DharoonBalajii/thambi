#!/usr/bin/env python3
"""Writes docs/DEPENDENCIES.md: every package in the Mac, Windows and phone apps, with its version,
where it is used, and its checksum where this repository has one.

Run it after changing a version:  python3 scripts/list-dependencies.py
It only reads files of this repository, needs nothing installed and never goes online. The list is
sorted and has no dates, so running it twice changes nothing.
"""

import json
import re
import sys
import xml.etree.ElementTree as xml
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LIST = ROOT / "docs" / "DEPENDENCIES.md"
XCODE = ROOT / "leanring-buddy.xcodeproj"
WINDOWS = ROOT / "windows"
PHONE = ROOT / "mobile"


def text(path):
    return path.read_text(encoding="utf-8")


def mac():
    """Swift packages (their checksum is the git commit) and the libraries the fetch scripts download."""
    addresses = re.findall(r'repositoryURL = "([^"]+)"', text(XCODE / "project.pbxproj"))
    named = {address.removesuffix(".git").lower() for address in addresses}
    resolved = XCODE / "project.xcworkspace" / "xcshareddata" / "swiftpm" / "Package.resolved"
    for pin in json.loads(text(resolved))["pins"]:
        address, state = pin["location"].removesuffix(".git"), pin["state"]
        where = "Mac app" if address.lower() in named else "Mac app, brought by another package"
        yield address.rsplit("/", 1)[-1], state.get("version") or state.get("branch", ""), where, f"git commit {state['revision']}"
    for script in ROOT.glob("scripts/fetch-*.sh"):
        values = dict(re.findall(r"^([A-Z_]+)=(\S+)$", text(script), re.MULTILINE))
        sums = [f"SHA-256 of the {name.removesuffix('_SHA').lower()} {value}" for name, value in sorted(values.items()) if name.endswith("_SHA")]
        yield script.stem.removeprefix("fetch-"), values["VERSION"], f"Mac app, fetched by scripts/{script.name}", "<br>".join(sums)


def windows():
    """NuGet packages. Their checksums, and the packages they bring along, are in the lock files that
    the first build on a Windows PC writes next to each project."""
    users, locked = {}, {}
    for project in WINDOWS.rglob("*.csproj"):
        for reference in xml.parse(project).iter("PackageReference"):
            users.setdefault(reference.get("Include"), set()).add(project.stem)
    for lock in WINDOWS.rglob("packages.lock.json"):
        for packages in json.loads(text(lock))["dependencies"].values():
            for name, package in packages.items():
                if "resolved" in package:
                    locked[(name, package["resolved"])] = package.get("contentHash", "")
    for package in xml.parse(WINDOWS / "Directory.Packages.props").iter("PackageVersion"):
        name, version = package.get("Include"), package.get("Version")
        checksum = locked.pop((name, version), "")
        yield name, version, ", ".join(sorted(users.get(name, ["not used"]))), f"SHA-512 {checksum}" if checksum else ""
    for (name, version), checksum in locked.items():
        yield name, version, "brought by another package", f"SHA-512 {checksum}" if checksum else ""


def phone():
    """Dart packages, from the lock file pub writes: two spaces before a name, four and six before what is known of it."""
    kinds = {"direct main": "phone app", "direct dev": "tests of the phone app", "transitive": "brought by another package"}
    lock = text(PHONE / "pubspec.lock").split("\npackages:\n", 1)[1].split("\nsdks:\n", 1)[0]
    for entry in re.split(r"^  (?=\S)", lock, flags=re.MULTILINE)[1:]:
        name = entry.split(":", 1)[0]
        known = {key: value.strip('"') for key, value in re.findall(r"^ {4,6}(\w+): (.+)$", entry, re.MULTILINE)}
        where = kinds.get(known["dependency"], known["dependency"])
        if known["source"] == "sdk":
            yield name, "the one in Flutter", where, ""
        else:
            yield name, known["version"], where, f"SHA-256 {known['sha256']}" if "sha256" in known else ""
    flutter = dict(re.findall(r"^ +FLUTTER_(VERSION|SHA256): (\S+)$", text(ROOT / ".github" / "workflows" / "checks.yml"), re.MULTILINE))
    yield "Flutter", flutter["VERSION"], "the checks on GitHub", f"SHA-256 of the archive for Linux {flutter['SHA256']}"


def android():
    """What Gradle fetches to build the phone app for Android, as far as this repository names it."""
    folder = PHONE / "android"
    for script in [*folder.glob("*.gradle.kts"), *folder.glob("app/*.gradle.kts")]:
        where = f"mobile/android/{script.relative_to(folder)}"
        for name, version in re.findall(r'id\("([^"]+)"\) version "([^"]+)"', text(script)):
            yield name, version, f"plugin in {where}", ""
        for name, version in re.findall(r'^\s*\w+\("([^":\s]+:[^":\s]+):([^":\s]+)"\)', text(script), re.MULTILINE):
            yield name, version, f"library in {where}", ""
    wrapper = text(folder / "gradle" / "wrapper" / "gradle-wrapper.properties")
    checksum = re.search(r"^distributionSha256Sum=(\S+)$", wrapper, re.MULTILINE)
    yield "Gradle", re.search(r"gradle-([\d.]+)-(?:all|bin)\.zip", wrapper)[1], "builds the phone app", f"SHA-256 {checksum[1]}" if checksum else ""


INTRODUCTION = """\
# What is inside the apps

Written by `scripts/list-dependencies.py` from the files that pin each version. Don't edit it by hand:
change the version where it is pinned, then run the script again.

The voices and speech models are not packages. The apps download them when they are first needed, and
their addresses and checksums are in `leanring-buddy/PocketVoice.swift` and
`windows/src/Thambi.Services/Speech/LocalModels.cs`.

Not listed, because no file here pins it: what the Windows packages bring along, until the first build
on a Windows PC has written a `packages.lock.json` for each project, and what Android's and Apple's
build tools fetch for the packages of the phone app.
"""


def main():
    parts = [INTRODUCTION]
    for title, read in [("Mac app", mac), ("Windows app", windows), ("Phone app", phone), ("Building the phone app for Android", android)]:
        rows = sorted(set(read()), key=lambda row: (row[0].lower(), row))
        # An empty table means that a file looks different now, not that nothing is used.
        if not rows or any(not row[0] or not row[1] for row in rows):
            sys.exit(f"Nothing was written: the versions for \"{title}\" could not be read.")
        lines = ["| Name | Version | Where | Checksum |", "|---|---|---|---|"]
        lines += ["| " + " | ".join(cell or "none here" for cell in row) + " |" for row in rows]
        parts.append(f"## {title}\n\n" + "\n".join(lines) + "\n")
    LIST.write_bytes("\n".join(parts).encode("utf-8"))
    print(f"{LIST.relative_to(ROOT)} is written")


if __name__ == "__main__":
    main()
