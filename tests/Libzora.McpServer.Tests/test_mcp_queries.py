import json
import os
import subprocess
import tempfile
import sqlite3
import uuid
import pathlib
import shutil
import sys

# Build Libzora.McpServer before running this integration test.
repo = str(pathlib.Path(__file__).resolve().parents[2])
local_dotnet = os.path.join(repo, '.dotnet', 'dotnet.exe' if os.name == 'nt' else 'dotnet')
dotnet = local_dotnet if os.path.isfile(local_dotnet) else shutil.which('dotnet')
framework = 'net10.0-windows10.0.19041.0' if sys.platform == 'win32' else 'net10.0'
server = os.path.join(repo, 'src', 'Libzora.McpServer', 'bin', 'Debug', framework, 'Libzora.McpServer.dll')
with tempfile.TemporaryDirectory(prefix='libzora-mcp-test-') as root:
    os.makedirs(os.path.join(root, 'data'))
    with open(os.path.join(root, 'data', 'app-settings.json'), 'w', encoding='utf-8') as settings:
        json.dump({'McpServer': {'Enabled': True, 'CollectionManageEnabled': True, 'ConvertBookEnabled': True}}, settings)
    process = subprocess.Popen([dotnet, server, '--root', root], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True, encoding='utf-8')
    def send(payload):
        process.stdin.write(json.dumps(payload, ensure_ascii=False) + '\n')
        process.stdin.flush()
    def request(number, method, params):
        send({'jsonrpc': '2.0', 'id': number, 'method': method, 'params': params})
        while True:
            line = process.stdout.readline()
            if not line:
                raise RuntimeError('MCP server closed unexpectedly: ' + str(process.poll()))
            response = json.loads(line)
            if response.get('id') == number:
                if 'error' in response:
                    raise AssertionError(response)
                return response['result']
    try:
        request(1, 'initialize', {'protocolVersion': '2025-06-18', 'capabilities': {}, 'clientInfo': {'name': 'libzora-test', 'version': '1'}})
        send({'jsonrpc': '2.0', 'method': 'notifications/initialized'})
        tools = {tool['name']: tool for tool in request(2, 'tools/list', {})['tools']}
        for name in ['list_library', 'search_books', 'list_book_annotations', 'list_bookmarks']:
            assert 'pageIndex' in tools[name]['inputSchema']['properties'], name
        for name in ['list_library', 'search_books']:
            assert 'collectionId' in tools[name]['inputSchema']['properties'], name
        assert 'bookFileId' in tools['send_to_kindle']['inputSchema']['properties']
        assert 'bookFileId' in tools['convert_book']['inputSchema']['properties']
        assert 'dryRun' in tools['convert_book']['inputSchema']['properties']
        def call(number, name, arguments):
            return request(number, 'tools/call', {'name': name, 'arguments': arguments})
        page = call(3, 'list_library', {'limit': 1, 'pageIndex': 2})
        assert not page.get('isError'), page
        result = page['structuredContent']
        assert result['pageIndex'] == 2 and result['pageSize'] == 1 and not result['hasMore'], result
        valid = call(4, 'create_collection', {'name': '😀' * 30})
        assert not valid.get('isError'), valid
        invalid = call(5, 'create_collection', {'name': '😀' * 31})
        assert invalid.get('isError') and '60 UTF-16' in str(invalid), invalid
        invalid_page = call(6, 'list_library', {'pageIndex': -1})
        assert invalid_page.get('isError'), invalid_page
        collection = valid['structuredContent']['collectionId']
        book, other_book, first_file, second_file, other_file = [str(uuid.uuid4()) for _ in range(5)]
        stamp = '2026-01-01T12:00:00.0000000+00:00'
        with sqlite3.connect(os.path.join(root, 'data', 'libzora.db')) as db:
            for book_id, title in [(book, 'Paging Book'), (other_book, 'Other Book')]:
                db.execute('INSERT INTO Books (Id, Title, Authors, CreatedAt, UpdatedAt) VALUES (?,?,?,?,?)', (book_id, title, 'Author', stamp, stamp))
            for file_id, book_id, relative in [(first_file, book, 'first.epub'), (second_file, book, 'second.epub'), (other_file, other_book, 'other.epub')]:
                with open(os.path.join(root, 'data', relative), 'w') as source:
                    source.write(relative)
                db.execute('INSERT INTO BookFiles (Id, BookId, Format, RelativePath, Size, Sha256) VALUES (?,?,?,?,?,?)', (file_id, book_id, 'epub', relative, 5, file_id))
            db.execute('INSERT INTO BookCollectionItems (CollectionId, BookId, AddedAt) VALUES (?,?,?)', (collection, book, stamp))
        db.close()
        page = call(7, 'list_library', {'limit': 1, 'collectionId': collection})['structuredContent']
        assert page['totalCount'] == 1 and page['books'][0]['id'] == book, page
        page = call(8, 'search_books', {'query': 'Book', 'limit': 1, 'pageIndex': 1})['structuredContent']
        assert page['totalCount'] == 2 and len(page['books']) == 1 and not page['hasMore'], page
        target_dir = os.path.join(root, 'not-created')
        preview = call(9, 'convert_book', {'bookId': book, 'bookFileId': second_file, 'targetFormat': 'pdf', 'outputDirectory': target_dir, 'dryRun': True})
        assert not preview.get('isError'), preview
        result = preview['structuredContent']
        assert result['dryRun'] and result['sourcePath'].endswith('second.epub') and not os.path.exists(target_dir), result
        mismatch = call(10, 'convert_book', {'bookId': book, 'bookFileId': other_file, 'targetFormat': 'pdf', 'dryRun': True})
        assert mismatch.get('isError') and 'does not belong' in str(mismatch), mismatch
        mismatch_send = call(11, 'send_to_kindle', {'bookId': book, 'bookFileId': other_file, 'channel': 'email'})
        assert mismatch_send.get('isError') and 'does not belong' in str(mismatch_send), mismatch_send
        library_preview = call(12, 'convert_book', {'bookId': book, 'bookFileId': first_file, 'targetFormat': 'pdf', 'dryRun': True})['structuredContent']
        expected_dir = os.path.join(root, 'data', 'library', book.replace('-', ''))
        assert library_preview['willAddToLibrary'] and os.path.dirname(library_preview['outputPath']) == expected_dir, library_preview
        assert not os.path.exists(expected_dir)
        print('MCP schemas, pagination/filtering, UTF-16 limits, file ownership and conversion dry-run passed')
    finally:
        process.terminate()
        process.wait(timeout=10)
