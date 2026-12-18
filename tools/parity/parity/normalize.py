"""Output normalization. Every rule here is documented in tools/parity/README.md.

A rule exists only for output that is genuinely non-deterministic or that is a rendering choice
(colour) rather than behaviour. Behavioural differences are never normalized: they are either
fixed or listed in known-differences.json.
"""
from __future__ import annotations

import re
from dataclasses import dataclass
from typing import Callable

_ANSI = re.compile(r"\x1b\[[0-?]*[ -/]*[@-~]")
# `Thu Sep 24 16:59:11 2026` (both servers' default time format)
_TIMESTAMP = re.compile(r"\b(?:Mon|Tue|Wed|Thu|Fri|Sat|Sun) (?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec) +\d{1,2} \d\d:\d\d:\d\d \d{4}\b")
_TOKEN = re.compile(r"PSYNC[0-9a-f]*[A-Za-z0-9_]*x\d+")
# A CONNINFO attribute line in examine: seconds online and a logout time, read off the wall clock.
_CONNINFO = re.compile(r"^(CONNINFO \[[^\]]*\]:) \d+ \d+ \d+ \d+ \d+$", re.MULTILINE)
# WHO, DOING and SESSION: a listing starts at its `Player Name` header and ends at its `There ...` footer.
_WHO_HEADER = re.compile(r"^Player Name +.*On For +Idle")
# One elapsed time in a WHO row's On For or Idle cell (`2s`, `1m 5s`, `01:02`), with the spaces before it.
_WHO_TIME = re.compile(r" +(?:\d+[ywdhms](?: \d+[ywdhms])*|\d+:\d\d)(?![^ ])")
# The lead of an engine notice, after any `[name] ` session tag: SharpMUSH's `[MAIL]`, `[CHAT] Warning:` or
# `[ZONE] Done:`, and PennMUSH's `MAIL:`, `CHAT:`, `GAME:` and `Warning:` for the same messages.
_NOTICE_LEAD = re.compile(
    r"^((?:\[[a-z][^\]]*\] )?)"
    r"(?:\[[A-Z][A-Z0-9_]*\](?: (?:Warning|Error|Done):)?|(?:MAIL|CHAT|GAME):(?: Warning:)?|Warning:) ",
    re.MULTILINE)


def _who_times(text: str) -> str:
    lines = text.split("\n")
    edge = None
    for i, line in enumerate(lines):
        if _WHO_HEADER.match(line):
            edge = line.index("Idle") + len("Idle")
            continue
        if edge is None:
            continue
        if not line or line.startswith("There "):
            edge = None
            continue
        cells = _WHO_TIME.sub(lambda m: "<T>".rjust(len(m.group(0))), line[:edge])
        lines[i] = cells + line[edge:]
    return "\n".join(lines)


@dataclass(frozen=True)
class Rule:
    name: str
    description: str
    apply: Callable[[str], str]


def _eol(text: str) -> str:
    return text.replace("\r\n", "\n").replace("\r", "\n")


RULES: list[Rule] = [
    Rule("eol", "CRLF/CR line endings become LF (telnet framing, not content).", _eol),
    Rule("ansi", "ANSI colour/style escape sequences are removed. SharpMUSH colours object names "
                 "and headers on connections where PennMUSH sends plain text; colour negotiation is "
                 "not what this harness compares.",
         lambda t: _ANSI.sub("", t)),
    Rule("timestamp", "Absolute timestamps like 'Thu Sep 24 16:59:11 2026' become <TIMESTAMP>.",
         lambda t: _TIMESTAMP.sub("<TIMESTAMP>", t)),
    Rule("conninfo", "The five numbers of a CONNINFO attribute line (time online, session count, last logout) "
                     "become <CONNINFO>; they are wall-clock figures.",
         lambda t: _CONNINFO.sub(r"\1 <CONNINFO>", t)),
    Rule("who-times", "In a WHO, DOING or SESSION listing, each On For and Idle time becomes <T>, right-aligned "
                      "in the same width, so the columns are still compared; they are wall-clock figures.",
         _who_times),
    Rule("notice-lead", "The lead of an engine notice becomes <NOTICE>: SharpMUSH writes it as a bracketed source "
                        "with a kind ('[MAIL] Done:', '[ZONE] Warning:'), PennMUSH as a plain 'MAIL:', 'CHAT:', "
                        "'GAME:' or 'Warning:'. The text after the lead is still compared, and a line with a lead "
                        "on one side only still differs.",
         lambda t: _NOTICE_LEAD.sub(r"\1<NOTICE> ", t)),
    Rule("sync-token", "The harness's own sync sentinels never appear in transcripts; if one leaks "
                       "into a line it becomes <SYNC>.",
         lambda t: _TOKEN.sub("<SYNC>", t)),
    Rule("trailing-ws", "Trailing spaces/tabs on each line are removed; a trailing blank line is dropped.",
         lambda t: "\n".join(line.rstrip(" \t") for line in t.split("\n")).rstrip("\n")),
]


def normalize(text: str) -> str:
    for rule in RULES:
        text = rule.apply(text)
    return text


# `#12:1790269900000` is an objid: dbref plus creation time, which differs on every run.
_DBREF = re.compile(r"#(-?\d+)(:\d{9,})?")
_ROOM_NUMBER = re.compile(r"(?i)\b(room number )(\d+)")


class DbrefCanonicalizer:
    """Maps one server's dbrefs onto a comparable numbering (rule `dbref`).

    * Anchors: objects the world fixture creates. SharpMUSH's importer may number them differently
      (before #1107 PennMUSH's #3 became SharpMUSH's #16). Each side reports where
      every anchor lives; anchor dbrefs are rewritten to the PennMUSH dbref, the reference.
    * New objects: anything at or above `first_free` was created by a scenario. It becomes
      #NEW<k>, numbered by first appearance on that side, so creation order is compared but
      allocation policy is not. The numbering restarts at every scenario file (`new_scope`), so a
      dbref printed on only one side in one scenario cannot shift the numbers of objects created in
      later ones. An object first printed in an earlier file keeps that label, shown as
      #NEW<k>@<scenario>, so a later file that names the wrong prior object still differs.
    * Objids (`#12:1790269900000`) keep their form but the creation time becomes <CTIME>.
    * Any other dbref on a non-reference side (`foreign_tag`, e.g. "S" for SharpMUSH) is that
      server's own system object, not PennMUSH's object with the same number: SharpMUSH's #3 is
      not PennMUSH's #3 (Wiz). It becomes #S3, so it can never match by accident.
    The import offset itself is reported by the `import.anchors` check, not hidden.
    """

    def __init__(self, anchors: dict[int, int], first_free: int, foreign_tag: str = ""):
        self._anchors = anchors
        self._first_free = first_free
        self._foreign_tag = foreign_tag
        self._new: dict[int, tuple[str, int]] = {}  # dbref -> (scope it was first seen in, k)
        self._scope = ""
        self._count = 0

    def new_scope(self, scope: str) -> None:
        """Restart #NEW<k> numbering for objects first seen from now on; called per scenario file."""
        self._scope, self._count = scope, 0

    def _canon(self, n: int) -> str:
        if n in self._anchors:
            return str(self._anchors[n])
        if n >= self._first_free:
            if n not in self._new:
                self._count += 1
                self._new[n] = (self._scope, self._count)
            scope, k = self._new[n]
            return f"NEW{k}" if scope == self._scope else f"NEW{k}@{scope}"
        return self._foreign_tag + str(n)

    def apply(self, text: str) -> str:
        text = _ROOM_NUMBER.sub(lambda m: m.group(1) + self._canon(int(m.group(2))), text)
        def one(m):
            if int(m.group(1)) < 0:
                return m.group(0)
            return "#" + self._canon(int(m.group(1))) + (":<CTIME>" if m.group(2) else "")
        return _DBREF.sub(one, text)
