import unittest

import release_announcement

URL = 'https://github.com/SharpMUSH/SharpMUSH/releases/tag/v1.2.0'

CHANGELOG = """# Changelog

## [Unreleased]

### Added

- Not released yet.

## [1.2.0] - 2026-12-10

### Added

- The sort type `keep` leaves a list in its own order. It also works in `unique()`.
- Lore, the bundled `lore` package: who knows what. Staff define circles.
- A wiki link can name a heading, e.g. `[[Dragons#Diet]]`. More text.
- A fourth entry.

### Fixed

- jobs 1.22.1: `+job <#>` says how to tick a step (`+job/check <#>=<step>`). And untick it.

[1.2.0]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.1.6...v1.2.0

## [1.1.6] - 2026-12-08

### Fixed

- Older.
"""


class SectionTests(unittest.TestCase):
    def test_reads_only_the_versions_section(self):
        body = release_announcement.section(CHANGELOG, '1.2.0')
        self.assertIn('sort type', body)
        self.assertNotIn('Older', body)
        self.assertNotIn('Not released yet', body)

    def test_missing_section_is_refused(self):
        with self.assertRaises(ValueError):
            release_announcement.section(CHANGELOG, '9.9.9')

    def test_reference_links_are_not_entries(self):
        groups = release_announcement.entries(release_announcement.section(CHANGELOG, '1.2.0'))
        self.assertEqual([heading for heading, _ in groups], ['Added', 'Fixed'])
        self.assertEqual(len(groups[0][1]), 4)


class SentenceTests(unittest.TestCase):
    def test_first_sentence(self):
        self.assertEqual(release_announcement.first_sentence('One thing. Two things.'), 'One thing.')

    def test_abbreviation_does_not_end_a_sentence(self):
        self.assertEqual(release_announcement.first_sentence('Use it, e.g. `x()`. Then more.'),
                         'Use it, e.g. `x()`.')

    def test_full_stop_inside_code_does_not_end_a_sentence(self):
        self.assertEqual(release_announcement.first_sentence('Run `a. B` now. Later.'), 'Run `a. B` now.')

    def test_long_entry_is_cut_at_a_word_outside_code(self):
        text = 'word ' * 50 + '`some code here` tail'
        cut = release_announcement.first_sentence(text, limit=260)
        self.assertTrue(cut.endswith('…'))
        self.assertLessEqual(len(cut), 260)
        self.assertEqual(cut.count('`') % 2, 0)


class PayloadTests(unittest.TestCase):
    def test_payload(self):
        payload = release_announcement.payload('1.2.0', URL, CHANGELOG)
        self.assertEqual(payload['allowed_mentions'], {'parse': []})
        embed, = payload['embeds']
        self.assertEqual(embed['title'], 'SharpMUSH 1.2.0')
        self.assertEqual(embed['url'], URL)
        self.assertEqual(embed['description'], '\n'.join([
            '**Added**',
            '- The sort type `keep` leaves a list in its own order.',
            '- Lore, the bundled `lore` package: who knows what.',
            '- A wiki link can name a heading, e.g. `[[Dragons#Diet]]`.',
            '- …and 1 more',
            '',
            '**Fixed**',
            '- jobs 1.22.1: `+job <#>` says how to tick a step (`+job/check <#>=<step>`).',
            '',
            f'[Full release notes]({URL})',
        ]))

    def test_long_section_fits_an_embed(self):
        entries = ''.join(f'- Entry {n} ' + 'x' * 400 + '\n' for n in range(40))
        changelog = '## [2.0.0]\n\n' + ''.join(f'### {h}\n\n{entries}\n' for h in ('Added', 'Changed', 'Fixed'))
        description = release_announcement.payload('2.0.0', URL, changelog)['embeds'][0]['description']
        self.assertLessEqual(len(description), release_announcement.EMBED_MAX)
        self.assertTrue(description.endswith(f'({URL})'))


if __name__ == '__main__':
    unittest.main()
