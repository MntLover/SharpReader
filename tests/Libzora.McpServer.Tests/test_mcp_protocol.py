"""Black-box MCP protocol tests. Set LIBZORA_MCP_TEST_SERVER to a built server DLL.

Run: python -m unittest discover -s tests/Libzora.McpServer.Tests -p test_mcp_protocol.py -v
The server and every test library use isolated temporary directories. No device tool is invoked.
"""
import http.client
import json
import os
from pathlib import Path
import queue
import shutil
import socket
import sqlite3
import subprocess
import tempfile
import threading
import time
import unittest
import uuid


REPO = Path(__file__).resolve().parents[2]
DOTNET = REPO / '.dotnet' / ('dotnet.exe' if os.name == 'nt' else 'dotnet')
if not DOTNET.is_file():
    DOTNET = Path(shutil.which('dotnet') or 'dotnet')
SERVER = os.environ.get('LIBZORA_MCP_TEST_SERVER')
INIT = {'protocolVersion': '2025-06-18', 'capabilities': {},
        'clientInfo': {'name': 'isolated-protocol-test', 'version': '1'}}
DEFAULT_DISABLED_WRITES = {
    'delete_book', 'delete_device_book', 'create_collection', 'rename_collection',
    'delete_collection', 'clear_collection', 'merge_collections',
    'add_book_to_collection', 'remove_book_from_collection',
    'update_book_metadata', 'restore_trash_item',
}


class Server:
    def __init__(self, http=False, settings=None, raw=None, track_region=False, region=None):
        self.installation = Path(tempfile.mkdtemp(prefix='libzora-mcp-protocol-'))
        self.root = (self.installation / 'regions' / 'international'
                     if region != 0 else self.installation)
        (self.root / 'data').mkdir(parents=True)
        (self.installation / 'data').mkdir(exist_ok=True)
        if region is not None:
            (self.installation / 'data' / 'account-session.json').write_text(
                json.dumps({'activeRegion': region}), encoding='utf-8')
        self.port = self.free_port() if http else None
        self.token = 'test-token-' + uuid.uuid4().hex
        self.settings = {'Enabled': True}
        if http:
            self.settings.update(Transport='http', HttpPort=self.port, AccessToken=self.token)
        if settings:
            self.settings.update(settings)
        self.write(raw if raw is not None else {'McpServer': self.settings})
        args = [str(DOTNET), SERVER, '--root', str(self.root)]
        if track_region:
            args.extend(['--installation-root', str(self.installation)])
        if http:
            args.append('--http')
        self.process = subprocess.Popen(args, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                        stderr=subprocess.PIPE, text=True, encoding='utf-8')
        self.output = queue.Queue()
        self.errors = []
        threading.Thread(target=self._read_stdout, daemon=True).start()
        threading.Thread(target=lambda: self.errors.extend(self.process.stderr), daemon=True).start()
        self.number = 0
        self.session = None
        if http:
            self.wait_http()

    @staticmethod
    def free_port():
        with socket.socket() as sock:
            sock.bind(('127.0.0.1', 0))
            return sock.getsockname()[1]

    def write(self, value):
        path = self.root / 'data' / 'app-settings.json'
        temporary = path.with_suffix('.tmp')
        temporary.write_text(value if isinstance(value, str) else json.dumps(value), encoding='utf-8')
        os.replace(temporary, path)

    def save(self, **changes):
        self.settings.update(changes)
        self.write({'McpServer': self.settings})

    def _read_stdout(self):
        for line in self.process.stdout:
            self.output.put(line)
        self.output.put(None)

    def wait_http(self):
        deadline = time.monotonic() + 30
        while time.monotonic() < deadline:
            if self.process.poll() is not None:
                raise AssertionError('server exited during HTTP startup: ' + ''.join(self.errors))
            try:
                status, _, _ = self.http_request('GET', '/health')
                if status == 200:
                    return
            except (OSError, http.client.HTTPException):
                time.sleep(.1)
        raise AssertionError('HTTP startup timed out: ' + ''.join(self.errors))

    def http_request(self, method, path, payload=None, token=None, host=None, origin=None):
        connection = http.client.HTTPConnection('127.0.0.1', self.port, timeout=10)
        headers = {'Accept': 'application/json, text/event-stream',
                   'Authorization': 'Bearer ' + (self.token if token is None else token)}
        if self.session:
            headers['Mcp-Session-Id'] = self.session
        if host:
            headers['Host'] = host
        if origin:
            headers['Origin'] = origin
        data = None if payload is None else json.dumps(payload)
        if data is not None:
            headers['Content-Type'] = 'application/json'
        try:
            connection.request(method, path, body=data, headers=headers)
            response = connection.getresponse()
            body = response.read().decode('utf-8')
            return response.status, dict(response.getheaders()), body
        finally:
            connection.close()

    def send(self, method, params=None, notification=False):
        self.number += 1
        payload = {'jsonrpc': '2.0', 'method': method, 'params': params or {}}
        if not notification:
            payload['id'] = self.number
        if self.port:
            status, headers, body = self.http_request('POST', '/mcp', payload)
            if notification:
                if status not in (200, 202, 204):
                    raise AssertionError((status, body))
                return None
            if status != 200:
                raise AssertionError((status, body))
            self.session = next((v for k, v in headers.items() if k.lower() == 'mcp-session-id'), self.session)
            if body.lstrip().startswith('event:') or body.lstrip().startswith('data:'):
                body = '\n'.join(line[5:].strip() for line in body.splitlines() if line.startswith('data:'))
            return json.loads(body)
        self.process.stdin.write(json.dumps(payload) + '\n')
        self.process.stdin.flush()
        if notification:
            return None
        deadline = time.monotonic() + 30
        while True:
            try:
                line = self.output.get(timeout=max(.01, deadline - time.monotonic()))
            except queue.Empty as exc:
                raise AssertionError('stdio response timed out: ' + ''.join(self.errors)) from exc
            if line is None:
                raise AssertionError('server closed stdout: ' + ''.join(self.errors))
            response = json.loads(line)
            if response.get('id') == self.number:
                return response

    def initialize(self):
        result = self.send('initialize', INIT)
        assert result.get('result', {}).get('protocolVersion') == INIT['protocolVersion'], result
        self.initialization = result['result']
        self.send('notifications/initialized', notification=True)

    def tools(self):
        return {tool['name']: tool for tool in self.send('tools/list')['result']['tools']}

    def call(self, name, arguments=None):
        return self.send('tools/call', {'name': name, 'arguments': arguments or {}})

    def seed_book(self):
        book = str(uuid.uuid4())
        stamp = '2026-01-01T12:00:00.0000000+00:00'
        with sqlite3.connect(self.root / 'data' / 'libzora.db') as db:
            db.execute('INSERT INTO Books (Id, Title, Authors, CreatedAt, UpdatedAt) VALUES (?,?,?,?,?)',
                       (book, 'Synthetic protocol fixture', 'Test author', stamp, stamp))
        return book

    def close(self):
        if self.process.poll() is None:
            self.process.terminate()
            try:
                self.process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                self.process.kill()
                self.process.wait(timeout=10)
        for stream in (self.process.stdin, self.process.stdout, self.process.stderr):
            stream.close()
        # SQLite may release its file handle a moment after process exit.
        for _ in range(10):
            try:
                shutil.rmtree(self.installation)
                break
            except (OSError, NotADirectoryError):
                time.sleep(.1)
        else:
            shutil.rmtree(self.installation, ignore_errors=True)


class ProtocolTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if not SERVER or not Path(SERVER).is_file() or not DOTNET.is_file():
            raise RuntimeError('Set LIBZORA_MCP_TEST_SERVER to the independently built server DLL and install the local SDK')

    def start(self, **kwargs):
        server = Server(**kwargs)
        self.addCleanup(server.close)
        server.initialize()
        return server

    def assert_unavailable(self, response):
        self.assertTrue('error' in response or response.get('result', {}).get('isError'), response)

    def test_stdio_schema_explicit_null_and_default_write_permissions(self):
        server = self.start()
        tools = server.tools()
        self.assertIn('get_book_metadata', tools)
        self.assertTrue(DEFAULT_DISABLED_WRITES.isdisjoint(tools), DEFAULT_DISABLED_WRITES & tools.keys())
        for name in DEFAULT_DISABLED_WRITES:
            self.assert_unavailable(server.call(name))
        schema = tools['get_book_metadata']
        self.assertIn('bookId', schema['inputSchema']['properties'])
        self.assertIn('bookId', schema['inputSchema']['required'])
        self.assertIn('outputSchema', schema)
        book = server.seed_book()
        response = server.call('get_book_metadata', {'bookId': book})
        self.assertFalse(response.get('result', {}).get('isError'), response)
        content = response['result']['structuredContent']
        self.assertEqual(content['title'], 'Synthetic protocol fixture')
        self.assertIn('progress', content)
        self.assertIsNone(content['progress'])
        self.assertIn('seriesIndex', content)
        self.assertIsNone(content['seriesIndex'])
        output = schema['outputSchema']
        self.assertIn('progress', output['properties'])
        self.assertIn('progress', output['required'])
        self.assertIn('null', json.dumps(output['properties']['progress']))

    def test_stdio_tool_list_changed_notification_after_permission_change(self):
        server = self.start()
        self.assertIs(server.initialization['capabilities']['tools']['listChanged'], True)
        self.assertIn('list_library', server.tools())
        server.save(BookLibraryEnabled=False)
        try:
            line = server.output.get(timeout=10)
        except queue.Empty as exc:
            raise AssertionError('tool list change notification timed out: ' + ''.join(server.errors)) from exc
        self.assertIsNotNone(line, 'server closed stdout before the notification')
        notification = json.loads(line)
        self.assertEqual('2.0', notification.get('jsonrpc'), notification)
        self.assertNotIn('id', notification, notification)
        self.assertEqual('notifications/tools/list_changed', notification.get('method'), notification)
        self.assertNotIn('list_library', server.tools())
        self.assert_unavailable(server.call('list_library'))

    def test_stdio_revoked_when_settings_switch_to_http(self):
        server = self.start()
        self.assertIn('list_library', server.tools())
        server.save(Transport='http', HttpPort=8765, AccessToken='unused-by-stdio')
        self.assertEqual({}, server.tools())
        self.assert_unavailable(server.call('list_library'))
        server.save(Transport='stdio')
        self.assertIn('list_library', server.tools())

    def test_stdio_live_revocation_and_invalid_settings_fail_closed(self):
        server = self.start()
        self.assertIn('list_library', server.tools())
        self.assertFalse(server.call('list_library')['result'].get('isError', False))
        server.save(BookLibraryEnabled=False)
        self.assertNotIn('list_library', server.tools())
        self.assert_unavailable(server.call('list_library'))
        server.save(BookLibraryEnabled=True, EditMetadataEnabled=True, RestoreTrashEnabled=True)
        self.assertIn('list_library', server.tools())
        self.assertIn('update_book_metadata', server.tools())
        self.assertIn('restore_trash_item', server.tools())
        server.save(EditMetadataEnabled=False, RestoreTrashEnabled=False)
        self.assertNotIn('update_book_metadata', server.tools())
        self.assertNotIn('restore_trash_item', server.tools())
        self.assert_unavailable(server.call('update_book_metadata'))
        self.assert_unavailable(server.call('restore_trash_item'))
        for invalid in ('{', '{}', '{"McpServer":null}', '{"McpServer":{"Enabled":"yes"}}'):
            with self.subTest(invalid=invalid):
                server.write(invalid)
                self.assertEqual({}, server.tools())
                self.assert_unavailable(server.call('list_library'))
        server.write({'McpServer': server.settings})
        (server.root / '.libzora-migrated.json').write_text('{}', encoding='utf-8')
        self.assertEqual({}, server.tools())
        self.assert_unavailable(server.call('list_library'))

    def test_http_session_auth_host_origin_rotation_and_revocation(self):
        server = self.start(http=True)
        self.assertIn('list_library', server.tools())
        self.assertFalse(server.call('list_library')['result'].get('isError', False))
        for kwargs in ({'token': ''}, {'token': 'wrong'},
                       {'host': f'localhost:{server.port}'},
                       {'host': f'evil.example:{server.port}'},
                       {'origin': 'http://evil.example'},
                       {'origin': f'http://127.0.0.1:{server.port + 1}'}):
            with self.subTest(request=kwargs):
                self.assertEqual(401, server.http_request('GET', '/health', **kwargs)[0])
                self.assertEqual(401, server.http_request('POST', '/mcp',
                                 {'jsonrpc': '2.0', 'id': 999, 'method': 'tools/list'}, **kwargs)[0])
        self.assertEqual(200, server.http_request('GET', '/health',
                         origin=f'http://127.0.0.1:{server.port}')[0])
        server.save(BookLibraryEnabled=False)
        self.assertNotIn('list_library', server.tools())
        self.assert_unavailable(server.call('list_library'))
        old_token = server.token
        server.token = 'rotated-' + uuid.uuid4().hex
        server.save(AccessToken=server.token, BookLibraryEnabled=True)
        self.assertEqual(401, server.http_request('GET', '/health', token=old_token)[0])
        self.assertEqual(200, server.http_request('GET', '/health')[0])
        self.assertIn('list_library', server.tools())
        server.write('{')
        self.assertEqual(401, server.http_request('GET', '/health')[0])
        self.assertEqual(401, server.http_request('POST', '/mcp', {'jsonrpc': '2.0', 'id': 999, 'method': 'tools/list'})[0])

    def test_region_change_revokes_existing_stdio_and_http_sessions(self):
        for http in (False, True):
            with self.subTest(http=http):
                server = self.start(http=http, track_region=True)
                self.assertIn('list_library', server.tools())
                (server.installation / 'data' / 'account-session.json').write_text(
                    '{"activeRegion":0}', encoding='utf-8')
                if http:
                    self.assertEqual(401, server.http_request('POST', '/mcp',
                                     {'jsonrpc': '2.0', 'id': 999, 'method': 'tools/list'})[0])
                    self.assertEqual(401, server.http_request('POST', '/mcp',
                                     {'jsonrpc': '2.0', 'id': 1000, 'method': 'tools/call',
                                      'params': {'name': 'list_library', 'arguments': {}}})[0])
                else:
                    self.assertEqual({}, server.tools())
                    self.assert_unavailable(server.call('list_library'))
                (server.installation / 'data' / 'account-session.json').write_text(
                    '{"activeRegion":1}', encoding='utf-8')
                self.assertIn('list_library', server.tools())

    def test_default_and_saved_regions_keep_their_own_permissions(self):
        for region in (None, 0, 1):
            with self.subTest(region=region):
                server = self.start(track_region=True, region=region)
                self.assertIn('list_library', server.tools())
                session = server.installation / 'data' / 'account-session.json'
                if region is None:
                    self.assertFalse(session.exists())
                    self.assertEqual(server.installation / 'regions' / 'international', server.root)
                else:
                    self.assertEqual(region, json.loads(session.read_text(encoding='utf-8'))['activeRegion'])
                for invalid in ('{', 'null', '{}', '{"activeRegion":99}'):
                    session.write_text(invalid, encoding='utf-8')
                    self.assertEqual({}, server.tools())
                    self.assert_unavailable(server.call('list_library'))

    def test_http_invalid_settings_cannot_start(self):
        for raw in ('{', '{}', '{"McpServer":{"Enabled":true,"Transport":"http","AccessToken":""}}'):
            with self.subTest(settings=raw), tempfile.TemporaryDirectory(prefix='libzora-mcp-invalid-') as root:
                data = Path(root) / 'data'
                data.mkdir()
                (data / 'app-settings.json').write_text(raw, encoding='utf-8')
                process = subprocess.run([str(DOTNET), SERVER, '--root', root, '--http'],
                                         capture_output=True, text=True, timeout=20)
                self.assertNotEqual(0, process.returncode, process.stderr)
                self.assertIn('HTTP MCP requires', process.stderr)


if __name__ == '__main__':
    unittest.main()
