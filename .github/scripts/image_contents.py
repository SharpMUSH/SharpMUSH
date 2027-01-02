#!/usr/bin/env python3
"""Whether an image is the same as one already published, so that an unchanged one is not published again.

    image_contents.py release <image> <version> [<built>]   gives the release an image already published,
                                                            or says that a new one must be pushed
    image_contents.py dev <image> [<built>]                 says whether :dev must be pushed

Two builds of the same program are never the same image: the layers carry times and the labels a version
and a commit. What an image consists of is hashed here instead, and the hash goes on the image as a label:
its Dockerfile, the images it is built on, the files copied from the repository, and the built program.
<built> is the `contents` stage of the image's Dockerfile, exported with one folder per platform. For the
update agent, which installs packages instead, it is a file that lists them with their versions.

Replacing a container has a price (the socket server's closes every connection), and the update agent,
Watchtower and the hosts all replace one when its tag names another image.

Writes to $GITHUB_OUTPUT: push (true or false) and contents (the hash for the label).
"""
import hashlib
import json
import os
import re
import shlex
import struct
import subprocess
import sys
from pathlib import Path

from release_images import IMAGES, released_versions, stable, tags

# The update agent's workflow publishes a release from a checkout of its tag.
ROOT = Path(os.environ.get('IMAGE_SOURCE') or Path(__file__).resolve().parents[2])
LABEL = 'org.sharpmush.contents'

# The game server and the all-in-one image are not here: the server holds the release's number, so each
# release has a new one.
SOURCES = {
    'renderer': ('SharpMUSH.RenderingWorker/Dockerfile', None, '.'),
    'socketserver': ('SharpMUSH.SocketServer/Dockerfile', None, '.'),
    'edge': ('deploy/fly/Dockerfile', 'edge', '.'),
    'updateagent': ('deploy/update-agent/Dockerfile', None, 'deploy/update-agent'),
}
# The stage whose result is exported and hashed file by file, so its own steps do not count.
BUILD_STAGE = 'build'


# --- the Dockerfile --------------------------------------------------------------------------------

def stages(text):
    """Each stage of a Dockerfile, in order: (name, the image it starts from, its other instructions)."""
    found = []
    lines = '\n'.join(line for line in text.splitlines() if not line.lstrip().startswith('#'))
    for line in lines.replace('\\\n', ' ').splitlines():
        line = line.strip()
        start = re.fullmatch(r'FROM\s+(?:--\S+\s+)*(\S+)(?:\s+AS\s+(\S+))?', line, re.IGNORECASE)
        if start:
            found.append((start[2] or str(len(found)), start[1], []))
        elif line and found:
            found[-1][2].append(line)
    return found


def copied(instruction):
    """(the stage or image a COPY takes from, or None; its sources), or None for another instruction."""
    match = re.match(r'(?:COPY|ADD)\s+(.*)', instruction, re.IGNORECASE)
    if not match:
        return None
    words = shlex.split(match[1])
    source = next((word.split('=', 1)[1] for word in words if word.startswith('--from=')), None)
    return source, [word for word in words if not word.startswith('--')][:-1]


def ingredients(text, target, arguments):
    """What one stage is made of: its instructions, the images behind it and the repository's files in it."""
    named = {name: (base, body) for name, base, body in stages(text)}
    waiting, seen = [target or list(named)[-1]], set()
    instructions, images, files = [], set(), set()
    while waiting:
        name = waiting.pop()
        if name in seen or name == BUILD_STAGE:
            continue
        seen.add(name)
        if name not in named:
            images.add(re.sub(r'\$\{(\w+)\}', lambda match: arguments[match[1]], name))
            continue
        base, body = named[name]
        waiting.append(base)
        instructions += body
        for instruction in body:
            source, paths = copied(instruction) or (None, [])
            if source:
                waiting.append(source)
            else:
                files.update(paths)
    return instructions, sorted(images), sorted(files)


# --- the built program -----------------------------------------------------------------------------

def module_id(assembly):
    """A .NET assembly's module id, the first entry of its GUID heap. The compiler makes it from all of the
    assembly's source, and a native program carries it even when none of the changed code is in the program."""
    root = assembly.find(b'BSJB')
    if root < 0:
        return None
    position = root + 16 + struct.unpack_from('<I', assembly, root + 12)[0]
    count = struct.unpack_from('<H', assembly, position + 2)[0]
    position += 4
    for _ in range(count):
        offset, size = struct.unpack_from('<II', assembly, position)
        end = assembly.index(b'\0', position + 8)
        if assembly[position + 8:end] == b'#GUID' and size >= 16:
            return assembly[root + offset:root + offset + 16]
        position = position + 8 + (end - position - 8) // 4 * 4 + 4
    return None


def without_ids(program, modules):
    """A native program with the ids that change with its source, rather than its code, set to zero."""
    if program[:5] != b'\x7fELF\x02':
        return program
    result = bytearray(program)
    for module in modules:
        at = program.find(module)
        while at >= 0:
            result[at:at + 16] = bytes(16)
            at = program.find(module, at + 16)
    table = struct.unpack_from('<Q', program, 40)[0]
    size, count, names = struct.unpack_from('<HHH', program, 58)
    section = lambda index: struct.unpack_from('<IIQQQQ', program, table + index * size)
    if not count:
        return bytes(result)
    strings = section(names)[4]
    for index in range(count):
        name, _, _, _, offset, length = section(index)
        name = program[strings + name:program.index(b'\0', strings + name)]
        # The linker's hash of the program, and the checksum of its separate debug file.
        if name in (b'.note.gnu.build-id', b'.gnu_debuglink'):
            result[offset:offset + length] = bytes(length)
    return bytes(result)


def built_files(directory):
    """Each built file and its hash. `app` is what goes into the image; `managed` names the ids to leave out."""
    if Path(directory).is_file():
        packages = Path(directory).read_text(encoding='utf-8').split()
        if not packages:
            raise ValueError(f'{directory} lists no packages')
        return {'packages': sorted(packages)}
    platforms = sorted(path for path in Path(directory).iterdir() if path.is_dir())
    if not platforms or any(not (platform / 'app').is_dir() for platform in platforms):
        raise ValueError(f'{directory} does not hold one built app per platform')
    result = {}
    for platform in platforms:
        modules = {module_id(path.read_bytes()) for path in (platform / 'managed').glob('*.dll')} - {None}
        if not modules:
            raise ValueError(f'{platform} holds no assemblies to read module ids from')
        for path in sorted((platform / 'app').rglob('*')):
            if path.is_file():
                content = without_ids(path.read_bytes(), modules)
                result[str(path.relative_to(directory))] = hashlib.sha256(content).hexdigest()
    return result


# --- the registry ----------------------------------------------------------------------------------

def inspect(reference, template):
    """What the registry says about an image, or None when it has none by that name."""
    found = subprocess.run(['docker', 'buildx', 'imagetools', 'inspect', reference, '--format', template],
                           text=True, capture_output=True)
    if found.returncode == 0:
        return json.loads(found.stdout)
    if 'not found' in found.stderr.lower():
        return None
    raise subprocess.CalledProcessError(found.returncode, found.args, found.stdout, found.stderr)


def digest(reference):
    manifest = inspect(reference, '{{json .Manifest}}')
    if manifest is None:
        raise ValueError(f'{reference} is not in its registry')
    return manifest['digest']


def published_contents(reference):
    """The label of a published image, or None without one or when its platforms disagree."""
    image = inspect(reference, '{{json .Image}}')
    if image is None:
        return None
    configs = [image] if 'config' in image else list(image.values())
    labels = {((config.get('config') or {}).get('Labels') or {}).get(LABEL) for config in configs}
    return labels.pop() if len(labels) == 1 else None


# --- the decision ----------------------------------------------------------------------------------

def contents(image, tag, built=None, root=ROOT):
    """The hash of everything `image` consists of, when the images it takes from SharpMUSH are on `tag`."""
    dockerfile, target, context = SOURCES[image]
    text = (root / dockerfile).read_text(encoding='utf-8')
    instructions, images, files = ingredients(text, target, {'SHARPMUSH_IMAGE_TAG': tag})
    parts = {
        'instructions': instructions,
        'images': {name: digest(name) for name in images},
        'files': {name: hashlib.sha256((root / context / name).read_bytes()).hexdigest() for name in files},
        'built': built_files(built) if built else {},
    }
    # The tag says which SharpMUSH image was read, not what is in it.
    parts['images'] = {name.rsplit(':', 1)[0] if name.startswith('sharpmush/') else name: value
                       for name, value in parts['images'].items()}
    print(json.dumps(parts, indent=2))
    return hashlib.sha256(json.dumps(parts, sort_keys=True).encode()).hexdigest()


def previous(version, released):
    """The newest full release below `version`, or None."""
    own = stable(version.split('-', 1)[0])
    below = [release for release in map(stable, released) if release and release < own]
    return '.'.join(map(str, max(below))) if below else None


def release(image, version, built):
    """Gives `version` an image already published when its contents are the same: its own, on a second run, or
    the release before it. Copying a manifest keeps its digest, so nothing that runs the image replaces it."""
    found = contents(image, version, built)
    released = released_versions()
    repository = IMAGES[image]
    for candidate in filter(None, [version, previous(version, released)]):
        if published_contents(f'{repository}:{candidate}') == found:
            names = [argument for tag in tags(version, released) for argument in ('-t', f'{repository}:{tag}')]
            subprocess.run(['docker', 'buildx', 'imagetools', 'create', *names, f'{repository}:{candidate}'], check=True)
            return found, f'{candidate}\'s image, because nothing in it changed'
    return found, None


def dev(image, built):
    found = contents(image, 'dev', built)
    same = published_contents(f'{IMAGES[image]}:dev') == found
    return found, 'the image it had, because nothing in it changed' if same else None


def main(argv):
    if len(argv) in (3, 4) and argv[0] == 'release' and argv[1] in SOURCES:
        found, kept = release(argv[1], argv[2], argv[3] if len(argv) == 4 else None)
        tag = argv[2]
    elif len(argv) in (2, 3) and argv[0] == 'dev' and argv[1] in SOURCES:
        found, kept = dev(argv[1], argv[2] if len(argv) == 3 else None)
        tag = 'dev'
    else:
        print(__doc__, file=sys.stderr)
        return 2
    line = f'{IMAGES[argv[1]]}:{tag} ' + (f'keeps {kept}.' if kept else 'is a new image.')
    print(line)
    with open(os.environ['GITHUB_OUTPUT'], 'a', encoding='utf-8') as output:
        output.write(f'push={str(kept is None).lower()}\ncontents={found}\n')
    with open(os.environ['GITHUB_STEP_SUMMARY'], 'a', encoding='utf-8') as summary:
        summary.write(f'- {line}\n')
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
