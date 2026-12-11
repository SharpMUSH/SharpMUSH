"""Discord announcement of a release: release_announcement.py <version> <release-url>

Prints the webhook payload (JSON) for the published release vX.Y.Z: one embed titled with the
version and linking the GitHub Release, whose text is the highlights of CHANGELOG.md's [X.Y.Z]
section, the first sentence of the first few entries under each heading. docker-publish.yml posts
it once the release's images are pushed, so the announcement never names an image that is not there.
The payload allows no mentions, so changelog text can never ping @everyone or a role.
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]

PER_HEADING = 3     # entries quoted under each heading; the rest are counted
SENTENCE_MAX = 280  # longest quoted entry, in characters
EMBED_MAX = 4096    # Discord's limit on an embed's description

# A sentence ends at . ! or ? before a capital, a digit or code, and not after "e.g" or "i.e".
SENTENCE_END = re.compile(r'(?<!\be\.g)(?<!\bi\.e)[.!?](?=\s+[A-Z0-9`])')


def section(changelog, version):
    """The text of the '## [version]' section, without its heading."""
    heading = re.search(rf'^## \[{re.escape(version)}\][^\n]*$', changelog, re.MULTILINE)
    if not heading:
        raise ValueError(f"CHANGELOG.md has no '## [{version}]' section.")
    return re.split(r'^## ', changelog[heading.end():], maxsplit=1, flags=re.MULTILINE)[0]


def entries(body):
    """[(heading, [entry, ...])] for each '### heading' in a section, in order."""
    groups = []
    for line in body.splitlines():
        if line.startswith('### '):
            groups.append((line[4:].strip(), []))
        elif line.startswith('- ') and groups:
            groups[-1][1].append(line[2:].strip())
        elif line[:1].isspace() and line.strip() and groups and groups[-1][1]:
            groups[-1][1][-1] += ' ' + line.strip()  # an entry wrapped onto more lines
    return [(heading, items) for heading, items in groups if items]


def first_sentence(text, limit=SENTENCE_MAX):
    """The entry's first sentence, cut at a word to `limit`, never leaving a code span open."""
    for match in SENTENCE_END.finditer(text):
        if text[:match.start()].count('`') % 2 == 0:
            text = text[:match.end()]
            break
    if len(text) <= limit:
        return text
    cut = text[:limit - 1].rsplit(' ', 1)[0]
    if cut.count('`') % 2:
        cut = cut[:cut.rfind('`')].rstrip()
    return cut.rstrip(',;:') + '…'


def highlights(body, url, per_heading=PER_HEADING):
    """The embed's text: each heading in bold, its first entries, and a link to the full notes."""
    for count in range(per_heading, 0, -1):
        parts = []
        for heading, items in entries(body):
            lines = [f'**{heading}**'] + [f'- {first_sentence(item)}' for item in items[:count]]
            if len(items) > count:
                lines.append(f'- …and {len(items) - count} more')
            parts.append('\n'.join(lines))
        parts.append(f'[Full release notes]({url})')
        text = '\n\n'.join(parts)
        if len(text) <= EMBED_MAX:
            return text
    return text[:EMBED_MAX - 1] + '…'


def payload(version, url, changelog):
    return {
        'allowed_mentions': {'parse': []},
        'embeds': [{
            'title': f'SharpMUSH {version}',
            'url': url,
            'description': highlights(section(changelog, version), url),
        }],
    }


def main(argv):
    if len(argv) != 2:
        print(__doc__, file=sys.stderr)
        return 2
    version, url = argv
    try:
        changelog = (ROOT / 'CHANGELOG.md').read_text(encoding='utf-8')
        print(json.dumps(payload(version, url, changelog), ensure_ascii=False))
    except (ValueError, OSError) as error:
        print(f'::error::{error}', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
