#!/usr/bin/env python3
"""Collect the package versions listed in examples/packages/newer-versions.yaml for games on a released server.

    newer_packages.py check         the list names this checkout's release, and versions that exist here
    newer_packages.py pack OUT      write OUT/packages (the listed packages) and OUT/bundled-packages.zip

pack needs the full history and the release's tag. The archive holds a folder for each package and catalogue.json,
which names the release and the commit it was made from.
"""
import io
import json
import re
import subprocess
import sys
import tarfile
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

from package_version_bumps import manifest_version, version_key

ROOT = Path(__file__).resolve().parents[2]
PACKAGES = "examples/packages"
LIST = f"{PACKAGES}/newer-versions.yaml"
ENTRY = re.compile(r"^  ([a-z0-9][a-z0-9-]*): *[\"']?([0-9][^\"'\s#]*)[\"']?\s*(?:#.*)?$")
DEPENDENCY = re.compile(r"^  - package: *([^\s#]+)\s*\n    version: *[\"']?([^\"'\n]+)", re.M)


def read_list(text):
    """The release the list is for and {package: version}."""
    server, packages, inside = None, {}, False
    for number, line in enumerate(text.splitlines(), 1):
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        if match := re.fullmatch(r"server: *[\"']?([^\"'\s#]+)[\"']?\s*(?:#.*)?", line):
            server = match.group(1)
        elif re.fullmatch(r"packages: *(\{\})?\s*(?:#.*)?", line):
            inside = True
        elif inside and (match := ENTRY.match(line)):
            if match.group(1) in packages:
                raise ValueError(f"{LIST} names {match.group(1)} twice.")
            packages[match.group(1)] = match.group(2)
        else:
            raise ValueError(f"{LIST} line {number} is not 'package: version': {line.strip()}")
    if server is None:
        raise ValueError(f"{LIST} does not name a server version.")
    return server, packages


def check(server, packages, current, read_manifest):
    """One line for each thing wrong with the list, read against the packages as they are now."""
    if server != current:
        return [f"{LIST} is for {server}, but SharpMUSHVersion is {current}. Name {current} and empty the list."]
    problems = []
    for package, version in packages.items():
        newest = manifest_version(read_manifest(package))
        if newest is None:
            problems.append(f"{package}: there is no {PACKAGES}/{package}/package.yaml.")
        elif version_key(version) is None:
            problems.append(f"{package}: {version} is not a version like 1.2.3.")
        elif version_key(version) > version_key(newest):
            problems.append(f"{package}: {version} is listed, but the package is at {newest}.")
    return problems


def accepts(constraint, version):
    """Whether a dependency's constraint (">=1.31", ">=1.0 <2") accepts a version."""
    def full(text):
        return version_key(".".join((text.split(".") + ["0", "0"])[:3]))
    tests = {">=": lambda a, b: a >= b, ">": lambda a, b: a > b, "<=": lambda a, b: a <= b,
             "<": lambda a, b: a < b, "": lambda a, b: a == b, "=": lambda a, b: a == b}
    parts = re.findall(r"(>=|<=|>|<|=)?\s*([0-9][0-9.]*)", constraint)
    return bool(parts) and all(tests[sign](version_key(version), full(number)) for sign, number in parts)


def unfit(packages, manifests, released):
    """One line for each listed package that is not newer than the release's own, or needs a package it would not have.

    manifests holds the listed packages' manifests; released reads a package's manifest as the release has it.
    """
    problems = []
    for package, version in packages.items():
        old = manifest_version(released(package))
        if old is None:
            problems.append(f"{package}: the release does not come with this package.")
            continue
        if version_key(version) <= version_key(old):
            problems.append(f"{package}: the release already has {old}.")
        for needed, constraint in DEPENDENCY.findall(manifests[package]):
            has = packages.get(needed) or manifest_version(released(needed))
            if has is None or not accepts(constraint, has):
                problems.append(f"{package} {version} needs {needed} {constraint}, but a game on the release would have "
                                f"{has or 'none'}. List a newer {needed} too.")
    return problems


def git(*arguments, text=True):
    return subprocess.run(["git", *arguments], cwd=ROOT, check=True, capture_output=True, text=text).stdout


def show(revision, path):
    """A file at a revision, or None when it is not there."""
    result = subprocess.run(["git", "show", f"{revision}:{path}"], cwd=ROOT, capture_output=True, text=True)
    return result.stdout if result.returncode == 0 else None


def commit_of(package, version):
    """The newest commit in which the package was at this version, so a later version on main is not taken instead."""
    for commit in git("log", "--format=%H", "HEAD", "--", f"{PACKAGES}/{package}").split():
        if manifest_version(show(commit, f"{PACKAGES}/{package}/package.yaml")) == version:
            return commit
    raise ValueError(f"{package}: no commit has version {version}.")


def pack(server, packages, out):
    tag = f"v{server}"
    commits = {package: commit_of(package, version) for package, version in packages.items()}
    manifests = {package: show(commit, f"{PACKAGES}/{package}/package.yaml") for package, commit in commits.items()}
    problems = unfit(packages, manifests, lambda package: show(tag, f"{PACKAGES}/{package}/package.yaml"))
    if problems:
        raise ValueError("\n".join(problems))

    folder = out / "packages"
    folder.mkdir(parents=True)
    with zipfile.ZipFile(out / "bundled-packages.zip", "w", zipfile.ZIP_DEFLATED) as archive:
        archive.writestr("catalogue.json", json.dumps({"server": server, "commit": git("rev-parse", "HEAD").strip()}))
        for package, commit in sorted(commits.items()):
            with tarfile.open(fileobj=io.BytesIO(git("archive", f"{commit}:{PACKAGES}/{package}", text=False))) as files:
                for file in sorted(files.getmembers(), key=lambda member: member.name):
                    if file.isfile():
                        content = files.extractfile(file).read()
                        archive.writestr(f"{package}/{file.name}", content)
                        target = folder / package / file.name
                        target.parent.mkdir(parents=True, exist_ok=True)
                        target.write_bytes(content)


def main(argv):
    if argv[:1] not in (["check"], ["pack"]) or len(argv) != (1 if argv[0] == "check" else 2):
        print(__doc__, file=sys.stderr)
        return 2
    try:
        server, packages = read_list((ROOT / LIST).read_text(encoding="utf-8"))
        current = ET.parse(ROOT / "Directory.Build.props").findtext(".//SharpMUSHVersion").strip()

        def read(package):
            path = ROOT / PACKAGES / package / "package.yaml"
            return path.read_text(encoding="utf-8") if path.is_file() else None

        problems = check(server, packages, current, read)
        if problems:
            raise ValueError("\n".join(problems))
        if argv[0] == "pack":
            pack(server, packages, Path(argv[1]))
        print(f"SharpMUSH {server}: " + (", ".join(f"{p} {v}" for p, v in sorted(packages.items())) or "no newer packages"))
        return 0
    except ValueError as error:
        print(error, file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
