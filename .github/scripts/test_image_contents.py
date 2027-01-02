import os
import struct
import tempfile
import unittest
from pathlib import Path
import unittest.mock as mock

import image_contents

MODULE = bytes(range(1, 17))


def assembly(identifier):
    """The start of a .NET assembly's metadata: two streams, the second the GUID heap."""
    version = b'v4.0.30319\0\0'
    streams = struct.pack('<II', 0, 0) + b'#~\0\0' + struct.pack('<II', 72, 16) + b'#GUID\0\0\0'
    root = b'BSJB' + struct.pack('<HHII', 1, 1, 0, len(version)) + version + struct.pack('<HH', 0, 2) + streams
    return b'MZ' + bytes(50) + root.ljust(72, b'\0') + identifier


def program(code=b'code', build_id=b'B' * 20, module=MODULE):
    """A 64-bit ELF file with a code section that holds a module id, a build id and a section name table."""
    names = b'\0.text\0.note.gnu.build-id\0.shstrtab\0'
    parts = [(1, code + module), (7, build_id), (26, names)]
    body, table = b'', bytes(64)
    for name, content in parts:
        table += struct.pack('<IIQQQQIIQQ', name, 1, 0, 0, 64 + len(body), len(content), 0, 0, 1, 0)
        body += content
    header = b'\x7fELF\x02\x01\x01'.ljust(16, b'\0') + struct.pack('<HHIQQQIHHHHHH', 3, 62, 1, 0, 0, 64 + len(body), 0, 64, 0, 0, 64, 4, 3)
    return header + body + table


class ProgramTests(unittest.TestCase):
    def test_a_module_id_is_read_from_the_guid_heap(self):
        self.assertEqual(image_contents.module_id(assembly(MODULE)), MODULE)
        self.assertIsNone(image_contents.module_id(b'not an assembly'))

    def test_only_the_ids_are_left_out(self):
        other = b'\xaa' * 16
        same = image_contents.without_ids(program(), {MODULE})
        self.assertEqual(same, image_contents.without_ids(program(build_id=b'C' * 20, module=other), {other}))
        self.assertNotEqual(same, image_contents.without_ids(program(code=b'c0de'), {MODULE}))
        self.assertEqual(image_contents.without_ids(b'{"json": true}', {MODULE}), b'{"json": true}')

    def test_every_platform_counts_and_an_empty_export_is_refused(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            with self.assertRaises(ValueError):
                image_contents.built_files(root)
            for platform in ('linux_amd64', 'linux_arm64'):
                (root / platform / 'app').mkdir(parents=True)
                (root / platform / 'managed').mkdir()
                (root / platform / 'app/game').write_bytes(program())
            with self.assertRaises(ValueError):
                image_contents.built_files(root)
            for platform in ('linux_amd64', 'linux_arm64'):
                (root / platform / 'managed/SharpMUSH.Game.dll').write_bytes(assembly(MODULE))
            self.assertEqual(list(image_contents.built_files(root)), ['linux_amd64/app/game', 'linux_arm64/app/game'])


    def test_installed_packages_count_in_any_order_and_an_empty_list_is_refused(self):
        with tempfile.TemporaryDirectory() as directory:
            packages = Path(directory, 'packages')
            packages.write_text('musl-1.2.5-r9\ndocker-cli-28.3.3-r1\n')
            self.assertEqual(image_contents.built_files(packages), {'packages': ['docker-cli-28.3.3-r1', 'musl-1.2.5-r9']})
            packages.write_text('')
            with self.assertRaises(ValueError):
                image_contents.built_files(packages)


class DockerfileTests(unittest.TestCase):
    def test_spaces_in_a_value_count(self):
        self.assertEqual(image_contents.stages('FROM  base  AS  last\nENV X="a  b"\n'), [('last', 'base', ['ENV X="a  b"'])])

    def read(self, image):
        dockerfile, target, _ = image_contents.SOURCES[image]
        return image_contents.ingredients((image_contents.ROOT / dockerfile).read_text(), target, {'SHARPMUSH_IMAGE_TAG': '1.5.0'})

    def test_a_built_image_counts_its_last_stage_and_not_how_it_was_built(self):
        for image in ('renderer', 'socketserver'):
            instructions, images, files = self.read(image)
            self.assertEqual(images, ['mcr.microsoft.com/dotnet/runtime-deps:11.0'])
            self.assertEqual(files, [])
            self.assertFalse([line for line in instructions if 'dotnet publish' in line])

    def test_the_edge_counts_the_images_it_copies_from_and_its_own_files(self):
        _, images, files = self.read('edge')
        self.assertEqual(images, ['caddy:2-alpine', 'mcr.microsoft.com/dotnet/aspnet:11.0', 'nats:2.14-alpine',
                                  'sharpmush/sharpmush-socketserver:1.5.0'])
        self.assertEqual(files, ['deploy/fly/Caddyfile', 'deploy/fly/start.sh', 'nats.conf'])

    def test_the_update_agent_counts_its_program_and_not_its_tests(self):
        self.assertEqual(self.read('updateagent')[2], ['agent.py'])

    def test_a_socket_server_kept_from_the_release_before_keeps_the_edge_too(self):
        with mock.patch.object(image_contents, 'digest', side_effect=lambda name: f'digest of {name.rsplit(":", 1)[0]}'), \
                mock.patch('builtins.print'):
            self.assertEqual(image_contents.contents('edge', '1.5.0'), image_contents.contents('edge', '1.5.1'))


class DecisionTests(unittest.TestCase):
    RELEASED = ['1.4.2', '1.5.0', '1.5.1', '1.6.0']

    def test_the_release_before_is_the_newest_one_below(self):
        self.assertEqual(image_contents.previous('1.5.1', self.RELEASED), '1.5.0')
        self.assertEqual(image_contents.previous('1.7.0-rc.1', self.RELEASED), '1.6.0')
        self.assertIsNone(image_contents.previous('1.0.0', self.RELEASED))

    def release(self, published, version='1.6.0'):
        with mock.patch.object(image_contents, 'contents', return_value='same'), \
                mock.patch.object(image_contents, 'released_versions', return_value=self.RELEASED), \
                mock.patch.object(image_contents, 'published_contents', side_effect=lambda name: published.get(name.rsplit(':', 1)[1])), \
                mock.patch.object(image_contents.subprocess, 'run') as run:
            _, kept = image_contents.release('socketserver', version, 'built')
        return kept, run

    def test_an_unchanged_image_gets_every_tag_of_the_release(self):
        kept, run = self.release({'1.5.1': 'same'})
        self.assertIn('1.5.1', kept)
        name = 'sharpmush/sharpmush-socketserver'
        self.assertEqual(run.call_args.args[0], ['docker', 'buildx', 'imagetools', 'create', '-t', f'{name}:1.6.0', '-t', f'{name}:1.6',
                                                 '-t', f'{name}:1', '-t', f'{name}:latest', f'{name}:1.5.1'])

    def test_a_changed_image_or_one_without_the_label_is_pushed(self):
        for published in ({'1.5.1': 'other'}, {'1.5.0': 'same'}, {}):
            kept, run = self.release(published)
            self.assertIsNone(kept)
            run.assert_not_called()

    def test_platforms_that_disagree_and_a_missing_tag_have_no_label(self):
        label = lambda value: {'config': {'Labels': {image_contents.LABEL: value}}}
        for image, expected in ((label('a'), 'a'), ({'linux/amd64': label('a'), 'linux/arm64': label('a')}, 'a'),
                                ({'linux/amd64': label('a'), 'linux/arm64': label('b')}, None), ({'config': {}}, None), (None, None)):
            with mock.patch.object(image_contents, 'inspect', return_value=image):
                self.assertEqual(image_contents.published_contents('x:1'), expected)

    def test_a_registry_that_fails_stops_the_release(self):
        answer = mock.Mock(returncode=1, stderr='503 Service Unavailable', stdout='', args=[])
        with mock.patch.object(image_contents.subprocess, 'run', return_value=answer):
            with self.assertRaises(image_contents.subprocess.CalledProcessError):
                image_contents.published_contents('x:1')

    def test_the_workflow_is_told_whether_to_push(self):
        for kept, expected in ((None, 'push=true\ncontents=abc\n'), ('kept', 'push=false\ncontents=abc\n')):
            with tempfile.TemporaryDirectory() as directory, mock.patch.object(image_contents, 'dev', return_value=('abc', kept)), \
                    mock.patch.dict(os.environ, GITHUB_OUTPUT=f'{directory}/out', GITHUB_STEP_SUMMARY=f'{directory}/summary'):
                self.assertEqual(image_contents.main(['dev', 'edge']), 0)
                self.assertEqual(Path(directory, 'out').read_text(), expected)


if __name__ == '__main__':
    unittest.main()
