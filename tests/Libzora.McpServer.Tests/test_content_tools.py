"""MCP content smoke tests. Run with: python test_content_tools.py DOTNET MCP_SERVER_DLL"""
import json
from contextlib import closing
import pathlib
import sqlite3
import subprocess
import sys
import tempfile
import uuid


def make_pdf(path):
    objects = [
        b'<< /Type /Catalog /Pages 2 0 R /Outlines 4 0 R >>',
        b'<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
        b'<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>',
        b'<< /Type /Outlines /First 5 0 R /Last 5 0 R /Count 1 >>',
        b'<< /Title (Test chapter) /Parent 4 0 R /Dest [3 0 R /Fit] >>',
    ]
    data = bytearray(b'%PDF-1.4\n')
    offsets = [0]
    for number, obj in enumerate(objects, 1):
        offsets.append(len(data))
        data.extend(f'{number} 0 obj\n'.encode() + obj + b'\nendobj\n')
    xref = len(data)
    data.extend(f'xref\n0 {len(offsets)}\n0000000000 65535 f \n'.encode())
    for offset in offsets[1:]:
        data.extend(f'{offset:010} 00000 n \n'.encode())
    data.extend(f'trailer\n<< /Size {len(offsets)} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n'.encode())
    path.write_bytes(data)


def main(dotnet, server):
    with tempfile.TemporaryDirectory(prefix='libzora-mcp-content-') as directory:
        root = pathlib.Path(directory)
        data = root / 'data'
        data.mkdir()
        (data / 'app-settings.json').write_text(json.dumps({'McpServer': {
            'Enabled': True, 'BookContentEnabled': True,
            'BookReflectionEnabled': True, 'TrashEnabled': True,
        }}), encoding='utf-8')
        process = subprocess.Popen([dotnet, server, '--root', directory], stdin=subprocess.PIPE,
                                   stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True, encoding='utf-8')
        next_id = 0

        def request(method, params):
            nonlocal next_id
            next_id += 1
            process.stdin.write(json.dumps({'jsonrpc': '2.0', 'id': next_id, 'method': method, 'params': params}) + '\n')
            process.stdin.flush()
            while True:
                line = process.stdout.readline()
                if not line:
                    raise AssertionError('MCP server exited unexpectedly')
                message = json.loads(line)
                if message.get('id') == next_id:
                    return message

        def call(name, arguments):
            response = request('tools/call', {'name': name, 'arguments': arguments})
            assert 'error' not in response, response
            result = response['result']
            assert not result.get('isError'), result
            return result.get('structuredContent')

        try:
            request('initialize', {'protocolVersion': '2025-06-18', 'capabilities': {},
                                   'clientInfo': {'name': 'content-tests', 'version': '1'}})
            process.stdin.write(json.dumps({'jsonrpc': '2.0', 'method': 'notifications/initialized'}) + '\n')
            process.stdin.flush()
            names = {tool['name'] for tool in request('tools/list', {})['result']['tools']}
            assert 'get_pdf_outline' in names
            book_id, file_id = str(uuid.uuid4()), str(uuid.uuid4())
            book_dir = data / 'library' / book_id.replace('-', '')
            book_dir.mkdir(parents=True)
            pdf = book_dir / 'test.pdf'
            make_pdf(pdf)
            timestamp = '2024-01-02T03:04:05+00:00'
            with closing(sqlite3.connect(data / 'libzora.db')) as database, database:
                database.execute('INSERT INTO Books (Id, Title, Authors, CreatedAt, UpdatedAt) VALUES (?, ?, ?, ?, ?)',
                                 (book_id, 'Test book', 'Test author', timestamp, timestamp))
                database.execute('INSERT INTO BookFiles (Id, BookId, Format, RelativePath, Size, Sha256) VALUES (?, ?, ?, ?, ?, ?)',
                                 (file_id, book_id, 'pdf', str(pdf.relative_to(data)), pdf.stat().st_size, 'test-pdf-hash'))
                database.executemany('INSERT INTO LibraryTrash (Id, Kind, BookId, Title, Size, DeletedAt, TrashPath, OriginalPath) VALUES (?, 0, ?, ?, 0, ?, ?, ?)',
                    [(str(uuid.uuid4()), book_id, f'Trash {index}', timestamp, 'trash', 'library') for index in range(205)])

            outline = call('get_pdf_outline', {'bookId': book_id, 'fileId': file_id})
            assert outline['bookId'] == book_id and outline['fileId'] == file_id, outline
            assert outline['pageCount'] == 1 and outline['outline'][0]['title'] == 'Test chapter', outline
            assert outline['outline'][0]['pageNumber'] == 1, outline
            assert 'path' not in outline
            invalid = request('tools/call', {'name': 'get_pdf_outline', 'arguments': {'bookId': book_id, 'fileId': str(uuid.uuid4())}})
            assert invalid.get('result', {}).get('isError') or 'error' in invalid, invalid

            assert call('get_book_reflection', {'bookId': book_id}) is None
            with closing(sqlite3.connect(data / 'libzora.db')) as database, database:
                database.execute('INSERT INTO ReaderBookReflections (BookId, Content, CreatedAt, UpdatedAt) VALUES (?, ?, ?, ?)',
                                 (book_id, 'abcdefghij', timestamp, '2024-02-03T04:05:06+00:00'))
            reflection = call('get_book_reflection', {'bookId': book_id, 'offset': 2, 'maxLength': 4})
            assert reflection['text'] == 'cdef' and reflection['offset'] == 2 and reflection['hasMore'], reflection
            assert reflection['createdAt'].startswith('2024-01-02') and reflection['updatedAt'].startswith('2024-02-03'), reflection

            first = call('list_trash', {'limit': 200})
            second = call('list_trash', {'limit': 200, 'offset': 200})
            assert first['total'] == 205 and len(first['items']) == 200 and first['hasMore'], first
            assert len(second['items']) == 5 and second['offset'] == 200 and not second['hasMore'], second
            assert {item['id'] for item in first['items']}.isdisjoint(item['id'] for item in second['items'])
            print('MCP PDF outline, reflection timestamps/null, and 205-item trash pagination passed')
        finally:
            process.terminate()
            process.wait(timeout=15)


if __name__ == '__main__':
    main(*sys.argv[1:])
