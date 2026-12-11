"""The git tag for the NuGet version a publish workflow ships.

    nuget_tag.py PREFIX CSPROJ [CSPROJ...]   writes tag and push to $GITHUB_OUTPUT

Every version on nuget.org has a tag, PREFIX and the version, on the commit it was built from. The
csproj files ship together, so their <Version> must agree. A release must be tagged at that version.
A manual run of a new version must run on main, and push=true tells the workflow to tag the commit
before it pushes. A manual run of a version already on nuget.org tags nothing.
"""
import json
import os
import subprocess
import sys
import urllib.error
import urllib.request
import xml.etree.ElementTree as ET


class Refused(Exception):
    pass


def plan(*, event, ref, sha, version, prefix, published, tagged):
    """The run's tag, and whether to push it; raises Refused if the run must not publish."""
    tag = f'{prefix}{version}'
    if event == 'release':
        if ref != f'refs/tags/{tag}':
            raise Refused(f'the release is tagged {ref.removeprefix("refs/tags/")}, but the version is {version}')
        return tag, False
    if published:
        return tag, False
    if ref != 'refs/heads/main':
        raise Refused(f'{version} is not on nuget.org yet, and a new version is published only from main')
    if tagged not in (None, sha):
        raise Refused(f'{tag} already marks {tagged}, not this commit')
    return tag, tagged is None


def package(csproj):
    """The csproj's (PackageId, Version)."""
    root = ET.parse(csproj).getroot()
    return root.findtext('.//PackageId'), root.findtext('.//Version')


def published(package_id, version):
    url = f'https://api.nuget.org/v3-flatcontainer/{package_id.lower()}/index.json'
    try:
        with urllib.request.urlopen(url) as response:
            return version.lower() in json.load(response)['versions']
    except urllib.error.HTTPError as error:
        if error.code == 404:
            return False
        raise


def tagged(tag):
    """The commit the remote tag marks, or None."""
    out = subprocess.run(['git', 'ls-remote', 'origin', f'refs/tags/{tag}', f'refs/tags/{tag}^{{}}'],
                         check=True, capture_output=True, text=True).stdout
    refs = {}
    for line in out.splitlines():
        commit, ref = line.split('\t')
        refs[ref] = commit
    # An annotated tag lists the tag object and, under ^{}, the commit it marks.
    return refs.get(f'refs/tags/{tag}^{{}}', refs.get(f'refs/tags/{tag}'))


def main(argv):
    if len(argv) < 2:
        print(__doc__, file=sys.stderr)
        return 2
    prefix, projects = argv[0], [package(path) for path in argv[1:]]
    versions = {version for _, version in projects}
    if len(versions) != 1:
        print(f'::error::These packages ship together but have different versions: {projects}')
        return 1
    package_id, version = projects[0]
    try:
        tag, push = plan(event=os.environ['GITHUB_EVENT_NAME'], ref=os.environ['GITHUB_REF'],
                         sha=os.environ['GITHUB_SHA'], version=version, prefix=prefix,
                         published=published(package_id, version), tagged=tagged(f'{prefix}{version}'))
    except Refused as refused:
        print(f'::error::Not publishing: {refused}.')
        return 1
    print(f'{package_id} {version}: tag {tag}' + (', pushed by this run' if push else ''))
    with open(os.environ['GITHUB_OUTPUT'], 'a', encoding='utf-8') as output:
        output.write(f'tag={tag}\npush={str(push).lower()}\n')
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
