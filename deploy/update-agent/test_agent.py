import json
import tempfile
import unittest
import unittest.mock as mock
from pathlib import Path

import agent

JOB_ID = '0f8fad5b-d9cb-469f-a165-70867728950e'
FOUND = {'renderer': {'service': 'renderer', 'revision': 'abc'}, 'server': {'service': 'sharpmush-server', 'revision': 'abc'},
         'socketserver': {'service': 'socketserver', 'revision': 'abc'}}


class TagTests(unittest.TestCase):
    def test_release_tags_sort_newest_first_with_prereleases_below_their_release(self):
        tags = ['1.0.0', '1.10.0', '1.2.0', '1.2.0-rc.1', 'dev', 'latest', '1', '1.2', 'sha-abc']
        ordered = sorted((tag for tag in tags if agent.RELEASE.fullmatch(tag)), key=agent.release_key, reverse=True)
        self.assertEqual(ordered, ['1.10.0', '1.2.0', '1.2.0-rc.1', '1.0.0'])

    def test_tag_pattern_refuses_anything_a_shell_or_compose_could_read(self):
        for tag in ('1.0.0', '1.0.0-rc.1', 'latest', 'dev'):
            self.assertTrue(agent.TAG.fullmatch(tag), tag)
        for tag in ('', '1.0', '../x', '1.0.0;rm', '${HOME}', 'v1.0.0', '1.0.0 ', 'main'):
            self.assertFalse(agent.TAG.fullmatch(tag), tag)

    def test_env_values_lose_their_quotes(self):
        with tempfile.TemporaryDirectory() as directory:
            env = Path(directory) / '.env'
            env.write_text('SHARPMUSH_IMAGE_TAG="1.0.0"\nOTHER=\'x\'\nPLAIN=y\n')
            self.assertEqual(agent.read_env(env), {'SHARPMUSH_IMAGE_TAG': '1.0.0', 'OTHER': 'x', 'PLAIN': 'y'})

    def test_inspect_keeps_what_it_found_when_a_container_is_gone(self):
        result = mock.Mock(returncode=1, stdout='[{"Id": "a"}]', stderr='Error: No such container: b')
        with mock.patch.object(agent, 'docker', return_value=result):
            self.assertEqual(agent.present('container', ['a', 'b']), [{'Id': 'a'}])

    def test_docker_times_are_cut_to_microseconds(self):
        self.assertEqual(agent.timestamp('2026-11-13T21:40:00.123456789Z'), '2026-11-13T21:40:00.123456Z')
        self.assertEqual(agent.timestamp('2026-11-13T21:40:00Z'), '2026-11-13T21:40:00Z')
        self.assertIsNone(agent.timestamp('0001-01-01T00:00:00Z'))
        self.assertIsNone(agent.timestamp('nonsense'))


class EnvFileTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.root = Path(self.directory.name)

    def tearDown(self):
        self.directory.cleanup()

    def test_write_tag_replaces_only_the_tag_and_keeps_the_mode(self):
        env = self.root / '.env'
        env.write_text('SHARPMUSH_DOMAIN=example.org\nSHARPMUSH_IMAGE_TAG=1.0.0\nRESTIC_PASSWORD=secret\n')
        env.chmod(0o600)
        agent.write_tag(env, '1.1.0')
        self.assertEqual(env.read_text(), 'SHARPMUSH_DOMAIN=example.org\nSHARPMUSH_IMAGE_TAG=1.1.0\nRESTIC_PASSWORD=secret\n')
        self.assertEqual(env.stat().st_mode & 0o777, 0o600)

    def test_write_tag_adds_a_missing_tag(self):
        env = self.root / '.env'
        env.write_text('SHARPMUSH_DOMAIN=example.org\n')
        agent.write_tag(env, 'latest')
        self.assertIn('SHARPMUSH_IMAGE_TAG=latest', env.read_text().splitlines())

    def test_write_tag_refuses_a_value_that_is_not_a_tag(self):
        env = self.root / '.env'
        env.write_text('SHARPMUSH_IMAGE_TAG=1.0.0\n')
        with self.assertRaises(ValueError):
            agent.write_tag(env, '1.0.0\nEVIL=1')
        self.assertEqual(env.read_text(), 'SHARPMUSH_IMAGE_TAG=1.0.0\n')

    def project(self, compose):
        (self.root / 'compose.yml').write_text(compose)
        return agent.Project({
            'com.docker.compose.project': 'sharpmush',
            'com.docker.compose.project.working_dir': str(self.root),
            'com.docker.compose.project.config_files': str(self.root / 'compose.yml'),
        })

    def test_tag_comes_from_env_then_the_compose_default(self):
        project = self.project('image: sharpmush/sharpmush-server:${SHARPMUSH_IMAGE_TAG:-1.0.0}\n')
        self.assertEqual(project.tag_from_env(), '1.0.0')
        (self.root / '.env').write_text('SHARPMUSH_IMAGE_TAG=latest\n')
        self.assertEqual(project.tag_from_env(), 'latest')

    def test_a_compose_file_that_fixes_its_tag_has_none_to_move(self):
        project = self.project('image: sharpmush/sharpmush-server:1.0.0\n')
        (self.root / '.env').write_text('SHARPMUSH_IMAGE_TAG=latest\n')
        self.assertIsNone(project.tag_from_env())

    def test_a_project_directory_not_mounted_at_its_own_path_is_refused(self):
        with self.assertRaises(RuntimeError):
            agent.Project({
                'com.docker.compose.project': 'sharpmush',
                'com.docker.compose.project.working_dir': '/no/such/directory',
                'com.docker.compose.project.config_files': '/no/such/directory/compose.yml',
            })


class TokenAndFolderTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)

    def test_a_token_is_written_once_and_read_after_that(self):
        file = self.root / 'run' / 'token'
        token = agent.shared_token('', str(file))
        self.assertGreaterEqual(len(token), agent.MIN_TOKEN)
        self.assertEqual(file.read_text().strip(), token)
        self.assertEqual(agent.shared_token('', str(file)), token)

    def test_a_token_from_the_environment_wins(self):
        file = self.root / 'token'
        self.assertEqual(agent.shared_token('e' * 40, str(file)), 'e' * 40)
        self.assertFalse(file.exists())
        self.assertEqual(agent.shared_token('', ''), '')

    def test_the_mounted_folder_is_linked_at_its_path_on_the_host(self):
        mount = self.root / 'mount'
        mount.mkdir()
        (mount / 'compose.yml').write_text('')
        host = self.root / 'srv' / 'game' / 'deploy'
        with mock.patch.object(agent, 'DEPLOY_MOUNT', mount):
            agent.link_directory(host)
            agent.link_directory(host)
        self.assertTrue((host / 'compose.yml').exists())


class AcceptTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        patcher = mock.patch.object(agent, 'STATE', Path(self.directory.name))
        patcher.start()
        self.addCleanup(patcher.stop)
        self.addCleanup(self.directory.cleanup)
        self.agent = agent.Agent()

    def accept(self, job):
        with mock.patch.object(agent.threading, 'Thread') as thread:
            self.agent.accept(job)
        return thread

    def test_a_job_runs_once_in_update_order(self):
        thread = self.accept({'id': JOB_ID, 'components': ['socketserver', 'renderer'], 'tag': None})
        thread.return_value.start.assert_called_once()
        self.assertEqual(self.agent.job['components'], ['renderer', 'socketserver'])
        self.assertEqual(self.agent.job['state'], 'running')
        self.agent.job['state'] = 'succeeded'
        again = self.accept({'id': JOB_ID, 'components': ['renderer'], 'tag': None})
        again.return_value.start.assert_not_called()

    def test_unknown_components_and_bad_tags_fail_without_running(self):
        for job in ({'id': JOB_ID, 'components': ['nats'], 'tag': None},
                    {'id': '1f8fad5b-d9cb-469f-a165-70867728950e', 'components': ['server'], 'tag': '$(reboot)'},
                    {'id': '2f8fad5b-d9cb-469f-a165-70867728950e', 'components': [], 'tag': None}):
            with self.subTest(job=job):
                thread = self.accept(job)
                thread.return_value.start.assert_not_called()
                self.assertEqual(self.agent.job['state'], 'failed')

    def test_a_malformed_id_is_ignored(self):
        thread = self.accept({'id': '../../etc', 'components': ['server'], 'tag': None})
        thread.return_value.start.assert_not_called()
        self.assertIsNone(self.agent.job)

    def test_a_second_job_waits_while_one_runs(self):
        self.accept({'id': JOB_ID, 'components': ['renderer'], 'tag': None})
        thread = self.accept({'id': '1f8fad5b-d9cb-469f-a165-70867728950e', 'components': ['server'], 'tag': None})
        thread.return_value.start.assert_not_called()
        self.assertEqual(self.agent.job['id'], JOB_ID)

    def test_a_job_running_when_the_agent_stopped_is_reported_failed(self):
        self.accept({'id': JOB_ID, 'components': ['renderer'], 'tag': None})
        restarted = agent.Agent()
        restarted.resume()
        self.assertEqual(restarted.job['state'], 'failed')
        self.assertIn(JOB_ID, restarted.done)

    def test_run_replaces_each_component_with_pull_then_up(self):
        self.accept({'id': JOB_ID, 'components': ['renderer', 'server'], 'tag': None})
        project = mock.Mock()
        project.compose.return_value = mock.Mock(returncode=0, stderr='')
        found = {name: FOUND[name] for name in ('renderer', 'server')}
        with mock.patch.object(agent, 'own_project', return_value=project), \
                mock.patch.object(agent, 'components', return_value=found), \
                mock.patch.object(self.agent, 'wait_ready') as wait_ready:
            self.agent.run(None)
        self.assertEqual([call.args for call in project.compose.call_args_list], [
            ('pull', '--quiet', 'renderer', 'sharpmush-server'),
            ('up', '-d', '--no-deps', 'renderer'),
            ('up', '-d', '--no-deps', 'sharpmush-server'),
        ])
        self.assertEqual([call.args[1] for call in wait_ready.call_args_list], ['renderer', 'server'])
        self.assertEqual(self.agent.job['state'], 'succeeded')
        self.assertEqual(json.loads((Path(self.directory.name) / 'job.json').read_text())['state'], 'succeeded')

    def test_run_stops_at_the_first_failure(self):
        self.accept({'id': JOB_ID, 'components': ['renderer', 'server'], 'tag': None})
        project = mock.Mock()
        project.compose.return_value = mock.Mock(returncode=1, stderr='pull access denied\n')
        found = {name: FOUND[name] for name in ('renderer', 'server')}
        with mock.patch.object(agent, 'own_project', return_value=project), \
                mock.patch.object(agent, 'components', return_value=found):
            self.agent.run(None)
        self.assertEqual(project.compose.call_count, 1)
        self.assertEqual(self.agent.job['state'], 'failed')
        self.assertIn('pull access denied', self.agent.job['message'])

    def test_run_refuses_a_tag_the_registry_does_not_have(self):
        self.accept({'id': JOB_ID, 'components': ['renderer', 'server', 'socketserver'], 'tag': '9.9.9'})
        project = mock.Mock()
        project.tag_from_env.return_value = '1.0.0'
        self.agent.registry['tags'] = ['1.0.0']
        with mock.patch.object(agent, 'own_project', return_value=project), \
                mock.patch.object(agent, 'components', return_value=FOUND), \
                mock.patch.object(agent, 'own_status', return_value=None), \
                mock.patch.object(self.agent, 'read_registry') as read_registry, \
                mock.patch.object(agent, 'write_tag') as write_tag:
            self.agent.run(None)
        read_registry.assert_called_once()
        write_tag.assert_not_called()
        self.assertIn('no release tagged 9.9.9', self.agent.job['message'])
        project.compose.assert_not_called()
        self.assertEqual(self.agent.job['state'], 'failed')

    def run_with(self, project, found=FOUND, wait_ready=None):
        with mock.patch.object(agent, 'own_project', return_value=project), \
                mock.patch.object(agent, 'components', return_value=found), \
                mock.patch.object(self.agent, 'wait_ready', side_effect=wait_ready) as waited:
            self.agent.run(None)
        return waited

    def test_a_component_built_on_the_host_is_not_replaced_by_the_published_one(self):
        self.accept({'id': JOB_ID, 'components': ['renderer', 'server'], 'tag': None})
        project = mock.Mock()
        self.run_with(project, found={**FOUND, 'server': {'service': 'sharpmush-server', 'revision': None}})
        project.compose.assert_not_called()
        self.assertIn('running server was built on this host', self.agent.job['message'])

    def test_a_failed_pull_replaces_nothing_and_puts_the_tag_back(self):
        self.accept({'id': JOB_ID, 'components': ['renderer', 'server', 'socketserver'], 'tag': '1.1.0'})
        env = Path(self.directory.name) / '.env'
        env.write_text('SHARPMUSH_IMAGE_TAG=1.0.0\nOTHER=1\n')
        project = mock.Mock(env_file=env)
        project.tag_from_env.return_value = '1.0.0'
        project.compose.return_value = mock.Mock(returncode=1, stderr='manifest for sharpmush-socketserver:1.1.0 not found\n')
        self.agent.registry['tags'] = ['1.1.0', '1.0.0']
        self.run_with(project)
        self.assertEqual([call.args[0] for call in project.compose.call_args_list], ['pull'])
        self.assertEqual(env.read_text(), 'SHARPMUSH_IMAGE_TAG=1.0.0\nOTHER=1\n')
        self.assertEqual(self.agent.job['state'], 'failed')

    def test_a_server_that_does_not_come_back_keeps_the_socket_server(self):
        self.accept({'id': JOB_ID, 'components': ['renderer', 'server', 'socketserver'], 'tag': None})
        project = mock.Mock()
        project.compose.return_value = mock.Mock(returncode=0, stderr='')

        def ready(_, name, service):
            if name == 'server':
                raise RuntimeError('The server did not come back.')

        self.run_with(project, wait_ready=ready)
        ups = [call.args[-1] for call in project.compose.call_args_list if call.args[0] == 'up']
        self.assertEqual(ups, ['renderer', 'sharpmush-server'])
        self.assertIn('did not come back', self.agent.job['message'])

    RUNNING = {'state': 'running', 'health': None}

    def test_waiting_for_the_server_reads_its_ready_endpoint_until_the_deadline(self):
        with mock.patch.object(agent, 'components', return_value={'server': self.RUNNING}), \
                mock.patch.object(agent, 'http_ready', side_effect=[False, False, True]) as ready, \
                mock.patch.object(agent.time, 'sleep'):
            self.agent.wait_ready(mock.Mock(), 'server', 'sharpmush-server')
        self.assertEqual(ready.call_count, 3)
        ready.assert_called_with('http://sharpmush-server:8080/ready')
        clock = iter([0, 0, 1000])
        with mock.patch.object(agent, 'components', return_value={'server': self.RUNNING}), \
                mock.patch.object(agent, 'http_ready', return_value=False), \
                mock.patch.object(agent.time, 'sleep'), \
                mock.patch.object(agent.time, 'monotonic', side_effect=lambda: next(clock)):
            with self.assertRaises(RuntimeError):
                self.agent.wait_ready(mock.Mock(), 'server', 'sharpmush-server')

    def test_a_running_renderer_is_not_ready_until_its_healthcheck_passes(self):
        states = [{'renderer': {'state': 'running', 'health': 'starting'}},
                  {'renderer': {'state': 'running', 'health': 'healthy'}}]
        with mock.patch.object(agent, 'components', side_effect=states) as found, \
                mock.patch.object(agent.time, 'sleep'):
            self.agent.wait_ready(mock.Mock(), 'renderer', 'renderer')
        self.assertEqual(found.call_count, 2)

    def test_an_unhealthy_renderer_stops_the_update_before_the_socket_server(self):
        self.accept({'id': JOB_ID, 'components': ['renderer', 'server', 'socketserver'], 'tag': None})
        project = mock.Mock()
        project.compose.return_value = mock.Mock(returncode=0, stderr='')
        unhealthy = {name: {**status, 'state': 'running', 'health': 'unhealthy'} for name, status in FOUND.items()}
        clock = iter([0, 0, 1000])
        with mock.patch.object(agent, 'own_project', return_value=project), \
                mock.patch.object(agent, 'components', return_value=unhealthy), \
                mock.patch.object(agent, 'http_ready', return_value=True), \
                mock.patch.object(agent.time, 'sleep'), \
                mock.patch.object(agent.time, 'monotonic', side_effect=lambda: next(clock)):
            self.agent.run(None)
        ups = [call.args[-1] for call in project.compose.call_args_list if call.args[0] == 'up']
        self.assertEqual(ups, ['renderer'])
        self.assertEqual(self.agent.job['state'], 'failed')
        self.assertIn('renderer did not come back', self.agent.job['message'])
        self.assertIn('unhealthy', self.agent.job['message'])

    def test_the_socket_server_is_ready_when_its_own_endpoint_answers(self):
        with mock.patch.object(agent, 'components', return_value={'socketserver': self.RUNNING}), \
                mock.patch.object(agent, 'http_ready', return_value=True) as ready:
            self.agent.wait_ready(mock.Mock(), 'socketserver', 'socketserver')
        ready.assert_called_once_with('http://socketserver:4202/ready')

    def test_the_socket_time_is_checked_and_held_to_half_an_hour(self):
        thread = self.accept({'id': JOB_ID, 'components': ['socketserver'], 'tag': None, 'socketNotBefore': 'soon'})
        thread.return_value.start.assert_not_called()
        self.assertEqual(self.agent.job['message'], 'That is not a time.')
        other = '1f8fad5b-d9cb-469f-a165-70867728950e'
        thread = self.accept({'id': other, 'components': ['socketserver'], 'tag': None, 'socketNotBefore': '2999-01-01T00:00:00Z'})
        when = thread.call_args.kwargs['args'][0]
        self.assertLessEqual(when, agent.now() + agent.MAX_SOCKET_DELAY)

    def test_the_most_recent_ids_are_kept(self):
        self.agent.done = [f'{index:08x}-0000-4000-8000-000000000000' for index in range(200)]
        self.accept({'id': JOB_ID, 'components': ['renderer'], 'tag': None})
        self.assertEqual(self.agent.done[-1], JOB_ID)
        self.assertEqual(len(self.agent.done), 200)
        self.assertNotIn('00000000-0000-4000-8000-000000000000', self.agent.done)


class UnchangedTests(unittest.TestCase):
    """Two releases can have the same socket server; replacing it would disconnect everyone for nothing."""

    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        patcher = mock.patch.object(agent, 'STATE', Path(directory.name))
        patcher.start()
        self.addCleanup(patcher.stop)
        self.agent = agent.Agent()
        self.found = {name: {**status, 'image': f'sharpmush/sharpmush-{name}', 'tag': '1.5.0', 'state': 'running', 'imageId': f'{name}-old'}
                      for name, status in FOUND.items()}
        self.pulled = {'sharpmush/sharpmush-renderer:1.5.1': 'renderer-old', 'sharpmush/sharpmush-server:1.5.1': 'server-new',
                       'sharpmush/sharpmush-socketserver:1.5.1': 'socketserver-old',
                       **{f'sharpmush/sharpmush-{name}:1.5.0': f'{name}-old' for name in FOUND}}

    def run_job(self, socket_not_before=None, tag='1.5.1'):
        self.agent.job = {'id': JOB_ID, 'components': list(FOUND), 'tag': None, 'state': 'running'}
        project = mock.Mock()
        project.tag_from_env.return_value = tag
        project.compose.return_value = mock.Mock(returncode=0, stderr='')
        with mock.patch.object(agent, 'own_project', return_value=project), \
                mock.patch.object(agent, 'components', return_value=self.found), \
                mock.patch.object(agent, 'present', side_effect=lambda _, names: [{'Id': self.pulled[name]} for name in names if name in self.pulled]), \
                mock.patch.object(self.agent, 'wait_ready'), \
                mock.patch.object(agent, 'wait_until') as waited, \
                mock.patch.object(self.agent.heard, 'wait') as heard:
            self.agent.run(socket_not_before)
        ups = [call.args[-1] for call in project.compose.call_args_list if call.args[0] == 'up']
        return ups, waited, heard

    def test_a_component_already_on_the_pulled_image_is_left_alone(self):
        ups, _, heard = self.run_job()
        self.assertEqual(ups, ['sharpmush-server'])
        self.assertEqual(self.agent.job['unchanged'], ['renderer', 'socketserver'])
        self.assertEqual(self.agent.job['state'], 'succeeded')
        heard.assert_not_called()

    def test_the_server_hears_of_it_first_when_players_were_warned(self):
        _, waited, heard = self.run_job(agent.now())
        heard.assert_called_once()
        waited.assert_not_called()

    def test_a_container_still_on_an_older_tag_is_compared_with_the_tag_the_game_follows(self):
        self.pulled['sharpmush/sharpmush-socketserver:1.5.1'] = 'socketserver-new'
        self.assertEqual(self.run_job()[0], ['sharpmush-server', 'socketserver'])

    def test_a_stopped_component_is_started_even_on_the_same_image(self):
        self.found['socketserver']['state'] = 'exited'
        self.assertEqual(self.run_job()[0], ['sharpmush-server', 'socketserver'])

    def test_an_image_docker_does_not_know_is_replaced(self):
        del self.pulled['sharpmush/sharpmush-renderer:1.5.1']
        self.assertEqual(self.run_job()[0], ['renderer', 'sharpmush-server'])


class MovesForwardTests(unittest.TestCase):
    SERVER = {'image': 'sharpmush/sharpmush-server', 'version': '2.0.0-rc.1'}

    def pulled(self, version):
        return mock.patch.object(agent, 'present', return_value=[{'Config': {'Labels': {'org.opencontainers.image.version': version}}}])

    def test_latest_naming_an_older_release_is_refused(self):
        with self.pulled('1.9.0'):
            with self.assertRaises(RuntimeError) as refused:
                agent.moves_forward(self.SERVER, 'latest')
        self.assertIn('not newer than the running 2.0.0-rc.1', str(refused.exception))

    def test_a_newer_release_passes(self):
        with self.pulled('2.0.0'):
            agent.moves_forward(self.SERVER, 'latest')

    def test_a_running_version_that_is_not_a_release_refuses_every_move_but_dev(self):
        for version in ('dev', None):
            server = {'image': 'sharpmush/sharpmush-server', 'version': version}
            with self.subTest(version=version), self.pulled('9.9.9'):
                with self.assertRaises(RuntimeError):
                    agent.moves_forward(server, 'latest')
                agent.moves_forward(server, 'dev')


class RegistryAndStateTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        patcher = mock.patch.object(agent, 'STATE', Path(self.directory.name) / 'state')
        patcher.start()
        self.addCleanup(patcher.stop)
        self.addCleanup(self.directory.cleanup)

    def test_the_first_poll_reads_the_registry_whatever_the_clock_says(self):
        worker = agent.Agent()
        with mock.patch.object(agent, 'components', return_value={}), mock.patch.object(agent, 'own_status', return_value=None), \
                mock.patch.object(agent.time, 'monotonic', return_value=120.0), \
                mock.patch.object(agent.threading, 'Thread') as thread:
            worker.report(mock.Mock(tag_from_env=mock.Mock(return_value='1.0.0')))
        thread.return_value.start.assert_called_once()

    def test_the_agent_reports_its_own_container_and_reads_its_tag(self):
        container = {'Image': 'sha256:1', 'Config': {'Image': 'sharpmush/sharpmush-update-agent:1.4.2', 'Labels': {}},
                     'State': {'Status': 'running'}}
        image = {'Config': {'Labels': {'org.opencontainers.image.version': '1.4.2'}},
                 'RepoDigests': ['sharpmush/sharpmush-update-agent@sha256:old']}
        worker = agent.Agent()
        with mock.patch.object(agent, 'components', return_value={}), mock.patch.object(agent, 'inspect', return_value=[container]), \
                mock.patch.object(agent, 'present', return_value=[image]), \
                mock.patch.object(agent, 'remote_digest', return_value='sha256:new'), mock.patch.object(agent, 'release_tags', return_value=[]):
            own = agent.own_status()
            worker.read_registry([own])
            reported = worker.report(mock.Mock(tag_from_env=mock.Mock(return_value='1.4.2')))['agent']
        self.assertEqual((reported['version'], reported['runningDigest'], reported['latestDigest']), ('1.4.2', 'sha256:old', 'sha256:new'))
        self.assertFalse({'health', 'imageId'} & set(reported))

    def test_the_agents_own_image_is_compared_with_the_tag_the_game_follows(self):
        own = {'image': agent.AGENT_IMAGE, 'tag': '1.5.0', 'runningDigest': 'sha256:same'}
        project = mock.Mock()
        project.tag_from_env.return_value = '1.5.1'
        worker = agent.Agent()
        with mock.patch.object(agent, 'components', return_value={}), mock.patch.object(agent, 'own_status', return_value=own), \
                mock.patch.object(agent, 'remote_digest', side_effect=lambda _, tag: {'1.5.1': 'sha256:same'}[tag]), \
                mock.patch.object(agent, 'release_tags', return_value=[]):
            worker.read_registry(worker.to_read(project, {}, own))
            self.assertEqual(worker.report(project)['agent']['latestDigest'], 'sha256:same')

    def test_a_component_left_on_an_older_tag_is_compared_with_the_tag_the_game_follows(self):
        worker = agent.Agent()
        project = mock.Mock()
        project.tag_from_env.return_value = 'latest'
        kept = {'component': 'socketserver', 'image': 'sharpmush/sharpmush-socketserver', 'tag': '1.5.0', 'runningDigest': 'sha256:old'}
        digests = {'1.5.0': 'sha256:old', 'latest': 'sha256:new'}
        with mock.patch.object(agent, 'components', return_value={'socketserver': kept}), mock.patch.object(agent, 'own_status', return_value=None), \
                mock.patch.object(agent, 'remote_digest', side_effect=lambda _, tag: digests[tag]), mock.patch.object(agent, 'release_tags', return_value=[]):
            worker.read_registry(worker.to_read(project, {'socketserver': kept}, None))
            reported = worker.report(project)['components'][0]
        self.assertEqual((reported['tag'], reported['latestDigest']), ('1.5.0', 'sha256:new'))

    def test_the_game_is_read_when_the_agents_own_image_is_not(self):
        def digest(repository, tag):
            if repository == agent.AGENT_IMAGE:
                raise agent.urllib.error.URLError('not found')
            return 'sha256:new'
        worker = agent.Agent()
        with mock.patch.object(agent, 'remote_digest', side_effect=digest), \
                mock.patch.object(agent, 'release_tags', return_value=['1.4.2']):
            worker.read_registry([{'image': 'sharpmush/sharpmush-server', 'tag': '1.4.2'}, {'image': agent.AGENT_IMAGE, 'tag': '1.4.2'}])
        self.assertEqual(worker.registry['tags'], ['1.4.2'])
        self.assertEqual(worker.registry['digests'], {'sharpmush/sharpmush-server:1.4.2': 'sha256:new'})
        self.assertIsNone(worker.error)

    def test_an_agent_under_another_image_name_is_not_reported(self):
        container = {'Config': {'Image': 'my-agent'}}
        with mock.patch.object(agent, 'inspect', return_value=[container]):
            self.assertIsNone(agent.own_status())

    def test_a_job_starts_even_when_its_state_cannot_be_saved(self):
        worker = agent.Agent()
        with mock.patch.object(agent, 'write_json', side_effect=OSError('No space left on device')), \
                mock.patch.object(agent.threading, 'Thread') as thread:
            started = worker.accept({'id': JOB_ID, 'components': ['renderer'], 'tag': None})
        self.assertTrue(started)
        thread.return_value.start.assert_called_once()


if __name__ == '__main__':
    unittest.main()
