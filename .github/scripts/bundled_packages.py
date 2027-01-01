#!/usr/bin/env python3
"""Write the server's list of bundled packages from the files in examples/packages/.

    bundled_packages.py write     bring SharpMUSH.Server/Services/BundledPackages.List.cs up to date
    bundled_packages.py check     fail when it is not

Each folder with a package.yaml is a bundled package. What it depends on, the handler it attaches to and whether it is
a bridge are in its manifest. When a game gets it is in the bundle.yaml beside the manifest, as one of INSTALL:

    install: first-boot           every new game has it
    install: setup                the setup wizard offers it ticked
    install: with-dependencies    it is installed wherever everything it depends on is
    install: by-hand              an administrator chooses it

Without a bundle.yaml, a manifest with "bridge: true" means with-dependencies, and any other means by-hand.

A package already in the list keeps its place, which is the order the setup wizard shows. A new one is put after
everything it depends on.
"""
import re
import sys
from pathlib import Path

from newer_packages import DEPENDENCY, PACKAGES, ROOT

LIST = "SharpMUSH.Server/Services/BundledPackages.List.cs"
INSTALL = ("first-boot", "setup", "with-dependencies", "by-hand")
ENTRY = re.compile(r'^\t\tnew\("([a-z0-9-]+)"', re.M)
BRIDGE = re.compile(r"^bridge: *true\s*(?:#.*)?$", re.M)
TARGET = re.compile(r"^ +target: *[\"']?\{\{\$(http|event)_handler\}\}", re.M)

HEADER = """\
// Written by .github/scripts/bundled_packages.py from examples/packages/. Do not edit: change a package's bundle.yaml
// or package.yaml, then run "python3 .github/scripts/bundled_packages.py write".
namespace SharpMUSH.Server.Services;

public static partial class BundledPackages
{
	/// <summary>
	/// Bundled packages in dependency order (a dependency precedes its dependents), which is also
	/// the order the offline catalogue and first-boot install walk them in.
	/// </summary>
	public static readonly IReadOnlyList<Descriptor> All =
	[
"""
FOOTER = "\t];\n}\n"


def read_install(package, text):
    """The value of install: in a bundle.yaml, which holds nothing else but comments."""
    lines = [line for line in text.splitlines() if line.strip() and not line.lstrip().startswith("#")]
    match = re.fullmatch(r"install: *([a-z-]+)\s*(?:#.*)?", lines[0]) if len(lines) == 1 else None
    if match is None or match.group(1) not in INSTALL:
        raise ValueError(f"{PACKAGES}/{package}/bundle.yaml must hold one line, 'install:' with one of "
                         f"{', '.join(INSTALL)}.")
    return match.group(1)


def order(known, depends):
    """The packages of known in their order, with each one that is new, or listed before something it depends on,
    after everything it depends on."""
    placed = []
    for package in dict.fromkeys(known):
        if package in depends and all(needed in placed for needed in depends[package]):
            placed.append(package)
    waiting = sorted(set(depends) - set(placed))
    while waiting:
        ready = next((package for package in waiting if all(needed in placed for needed in depends[package])), None)
        if ready is None:
            raise ValueError(f"These packages depend on each other in a loop: {', '.join(waiting)}.")
        waiting.remove(ready)
        after = max((placed.index(needed) for needed in depends[ready]), default=len(placed) - 1)
        placed.insert(after + 1, ready)
    return placed


def render(packages, known):
    """The list as C#. packages holds each package's (manifest, bundle.yaml or None); known is the order so far."""
    depends, install = {}, {}
    for package, (manifest, bundle) in packages.items():
        depends[package] = [needed for needed, _ in DEPENDENCY.findall(manifest)]
        if missing := [needed for needed in depends[package] if needed not in packages]:
            raise ValueError(f"{package} depends on {', '.join(missing)}, which is not bundled, so it could not be "
                             "installed without a network.")
        install[package] = (read_install(package, bundle) if bundle is not None
                            else "with-dependencies" if BRIDGE.search(manifest) else "by-hand")

    def at_first_boot(package):
        return install[package] == "first-boot" or (
            install[package] == "with-dependencies" and all(at_first_boot(needed) for needed in depends[package]))

    lines = []
    for package in order(known, depends):
        handlers = set(TARGET.findall(packages[package][0]))
        # The list names one handler. A package that attaches to both, as jobs does, is listed with the HTTP handler.
        handler = "Http" if "http" in handlers else "Event" if handlers else "None"
        arguments = [f'"{package}"', f"BundledPackageHandler.{handler}",
                     f"InstallAtFirstBoot: {str(at_first_boot(package)).lower()}"]
        if install[package] == "with-dependencies":
            arguments.append("Bridge: true")
        if install[package] == "setup":
            arguments.append("SuggestAtSetup: true")
        lines.append(f"\t\tnew({', '.join(arguments)}),\n")
    return HEADER + "".join(lines) + FOOTER


def read_packages(root):
    return {manifest.parent.name: (manifest.read_text(encoding="utf-8"),
                                   bundle.read_text(encoding="utf-8") if bundle.exists() else None)
            for manifest in sorted((root / PACKAGES).glob("*/package.yaml"))
            for bundle in [manifest.with_name("bundle.yaml")]}


def main(arguments):
    if arguments not in (["write"], ["check"]):
        print(__doc__)
        return 2
    path = ROOT / LIST
    current = path.read_text(encoding="utf-8") if path.exists() else ""
    try:
        packages = read_packages(ROOT)
        wanted = render(packages, ENTRY.findall(current))
    except ValueError as problem:
        print(f"::error::{problem}")
        return 1
    if arguments == ["write"]:
        path.write_text(wanted, encoding="utf-8", newline="\n")
    elif wanted != current:
        print(f"::error file={LIST}::The list of bundled packages does not match {PACKAGES}. "
              "Run: python3 .github/scripts/bundled_packages.py write")
        return 1
    print(f"{len(packages)} bundled packages listed.")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
