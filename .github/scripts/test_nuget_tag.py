import shutil
import tempfile
import unittest
from pathlib import Path

import nuget_tag

SHA = 'a' * 40
OTHER = 'b' * 40


def plan(**overrides):
    run = dict(event='workflow_dispatch', ref='refs/heads/main', sha=SHA, version='4.2.0',
               prefix='plugin-nuget/v', published=False, tagged=None)
    return nuget_tag.plan(**{**run, **overrides})


class PlanTests(unittest.TestCase):
    def test_release_at_the_version_publishes_without_tagging(self):
        self.assertEqual(plan(event='release', ref='refs/tags/plugin-nuget/v4.2.0', tagged=SHA),
                         ('plugin-nuget/v4.2.0', False))

    def test_release_at_another_version_is_refused(self):
        with self.assertRaisesRegex(nuget_tag.Refused, 'tagged plugin-nuget/v4.1.0, but the version is 4.2.0'):
            plan(event='release', ref='refs/tags/plugin-nuget/v4.1.0')

    def test_manual_run_of_a_new_version_tags_main(self):
        self.assertEqual(plan(), ('plugin-nuget/v4.2.0', True))

    def test_manual_rerun_after_tagging_does_not_tag_again(self):
        self.assertEqual(plan(tagged=SHA), ('plugin-nuget/v4.2.0', False))

    def test_manual_run_of_a_published_version_tags_nothing(self):
        self.assertEqual(plan(ref='refs/heads/feature', published=True), ('plugin-nuget/v4.2.0', False))

    def test_manual_run_of_a_new_version_off_main_is_refused(self):
        with self.assertRaisesRegex(nuget_tag.Refused, 'published only from main'):
            plan(ref='refs/heads/feature')

    def test_manual_run_when_the_tag_marks_another_commit_is_refused(self):
        with self.assertRaisesRegex(nuget_tag.Refused, f'already marks {OTHER}'):
            plan(tagged=OTHER)


class PackageTests(unittest.TestCase):
    def test_reads_the_package_id_and_version(self):
        root = Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, root)
        csproj = root / 'Example.csproj'
        csproj.write_text('<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n'
                          '    <PackageId>SharpMUSH.Example</PackageId>\n    <Version>1.2.3</Version>\n'
                          '  </PropertyGroup>\n</Project>\n', encoding='utf-8')
        self.assertEqual(nuget_tag.package(csproj), ('SharpMUSH.Example', '1.2.3'))

    def test_the_packages_that_ship_together_agree(self):
        root = Path(__file__).resolve().parents[2]
        library = nuget_tag.package(root / 'SharpMUSH.Library/SharpMUSH.Library.csproj')
        generated = nuget_tag.package(
            root / 'SharpMUSH.Implementation.Generated/SharpMUSH.Implementation.Generated.csproj')
        self.assertEqual(library[1], generated[1])


if __name__ == '__main__':
    unittest.main()
