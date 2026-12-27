"""真实双服务进程竞争同一模板版本，必须恰有一个提交者且失败方不能覆盖。"""
import concurrent.futures
import hashlib
import json
import pathlib
import queue
import subprocess
import tempfile
import threading
from datetime import datetime, timezone
from verify_stdio import ROOT, DLL


class Client:
    def __init__(self, directory):
        self.process = subprocess.Popen(['dotnet', str(DLL), '--template-directory', directory],
                                        stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                        text=True, encoding='utf-8')
        self.responses = queue.Queue()
        threading.Thread(target=lambda: [self.responses.put(line) for line in self.process.stdout], daemon=True).start()
        self.next_id = 0
        self.request('initialize', dict(protocolVersion='2025-11-25', capabilities={}, clientInfo=dict(name='race', version='1')))
        self.process.stdin.write(json.dumps(dict(jsonrpc='2.0', method='notifications/initialized')) + '\n')
        self.process.stdin.flush()

    def request(self, method, params):
        self.next_id += 1
        self.process.stdin.write(json.dumps(dict(jsonrpc='2.0', id=self.next_id, method=method, params=params)) + '\n')
        self.process.stdin.flush()
        response = json.loads(self.responses.get(timeout=30))
        assert response['id'] == self.next_id and 'error' not in response, response
        return response['result']

    def call(self, tool_name, **arguments):
        return self.request('tools/call', dict(name=tool_name, arguments=arguments))

    def close(self):
        self.process.stdin.close()
        try:
            self.process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            self.process.kill()
            self.process.wait()
        assert self.process.returncode == 0, self.process.stderr.read()


def payload(result):
    assert not result['isError'], result
    return json.loads(result['content'][0]['text'])


def verify():
    artifacts = ROOT / '.artifacts/mcp-tests'
    artifacts.mkdir(parents=True, exist_ok=True)
    binary_hash = hashlib.sha256(DLL.read_bytes()).hexdigest()
    races = []
    with tempfile.TemporaryDirectory(prefix='concurrent-', dir=artifacts) as directory:
        clients = []
        try:
            clients = [Client(directory), Client(directory)]
            blank = payload(clients[0].call('create_template'))['content']
            for format in ['json', 'xml', 'frx']:
                file_name = 'race.' + format
                original = payload(clients[0].call('save_template', content=blank, fileName=file_name, outputFormat=format))
                snapshots = [payload(client.call('read_template', fileName=file_name)) for client in clients]
                assert snapshots[0]['sha256'] == snapshots[1]['sha256'] == original['sha256']
                candidates = []
                for index in range(2):
                    model = json.loads(blank)
                    model['name'] = f'{format}-writer-{index}'
                    candidates.append(json.dumps(model))
                barrier = threading.Barrier(2)

                def save(index):
                    barrier.wait(timeout=10)
                    return clients[index].call('save_template', content=candidates[index], fileName=file_name,
                                               outputFormat=format, expectedSha256=snapshots[index]['sha256'])

                with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
                    results = list(pool.map(save, range(2)))
                winners = [index for index, result in enumerate(results) if not result['isError']]
                assert len(winners) == 1, results
                winner = winners[0]
                winner_result = payload(results[winner])
                saved = pathlib.Path(directory, file_name).read_bytes()
                assert hashlib.sha256(saved).hexdigest() == winner_result['sha256'].lower()
                actual = payload(clients[0].call('read_template', fileName=file_name))
                assert json.loads(actual['content'])['name'] == f'{format}-writer-{winner}'
                loser = 1 - winner
                retry = clients[loser].call('save_template', content=candidates[loser], fileName=file_name,
                                          outputFormat=format, expectedSha256=snapshots[loser]['sha256'])
                assert retry['isError'] and 'TEMPLATE_CONFLICT' in retry['content'][0]['text']
                assert pathlib.Path(directory, file_name).read_bytes() == saved
                races.append(dict(format=format, winner=winner, loserRejected=True, staleRetryRejected=True))
            assert not list(pathlib.Path(directory).glob('*.tmp'))
        finally:
            for client in clients:
                client.close()
    assert hashlib.sha256(DLL.read_bytes()).hexdigest() == binary_hash
    (artifacts / 'concurrent.json').write_text(json.dumps(dict(completedUtc=datetime.now(timezone.utc).isoformat(),
        sha256=binary_hash, processes=2, races=races, passed=True), indent=2), encoding='utf-8')
    print('MCP concurrent: 2 processes, 3 formats, exactly one winner and stale retry rejected.')


if __name__ == '__main__':
    verify()
