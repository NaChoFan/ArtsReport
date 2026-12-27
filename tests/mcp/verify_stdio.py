"""启动真实MCP进程，验证协议及产品模板往返；不执行脚本或访问设备。"""
import json
import pathlib
import queue
import subprocess
import tempfile
import threading
import hashlib
import html
from datetime import datetime, timezone

ROOT = pathlib.Path(__file__).resolve().parents[2]
DLL = ROOT / 'src/ArtsReport.Mcp/bin/Release/net8.0/ArtsReport.Mcp.dll'


def verify():
    binary_hash = hashlib.sha256(DLL.read_bytes()).hexdigest()
    artifacts = ROOT / '.artifacts/mcp-tests'
    artifacts.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='stdio-', dir=artifacts) as directory:
        process = subprocess.Popen(['dotnet', str(DLL), '--template-directory', directory],
                                   stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                   text=True, encoding='utf-8')
        responses = queue.Queue()
        threading.Thread(target=lambda: [responses.put(line) for line in process.stdout], daemon=True).start()
        count = 0

        def send(method, params=None, notification=False):
            nonlocal count
            count += 1
            message = dict(jsonrpc='2.0', method=method)
            if not notification:
                message['id'] = count
            if params is not None:
                message['params'] = params
            process.stdin.write(json.dumps(message, ensure_ascii=False) + '\n')
            process.stdin.flush()
            if notification:
                return None
            response = json.loads(responses.get(timeout=30))
            assert response['id'] == count, response
            return response

        def call(tool_name, error=False, **arguments):
            result = send('tools/call', dict(name=tool_name, arguments=arguments))['result']
            assert result['isError'] == error, result
            return result if error else json.loads(result['content'][0]['text'])

        try:
            assert send('tools/list')['error']['code'] == -32600
            assert send('initialize', {})['error']['code'] == -32602
            assert send('initialize', dict(protocolVersion='2025-11-25', capabilities={},
                                          clientInfo=dict(name='verification', version='1')))['result']['protocolVersion'] == '2025-11-25'
            send('notifications/initialized', notification=True)
            assert send('initialize', {})['error']['code'] == -32600
            assert len(send('tools/list')['result']['tools']) == 9
            discovered = call('describe_model')
            known_types = {item['name']: item for item in discovered['types']}
            assert {'ReportDocument', 'TableObject', 'TableCell', 'BarcodeKind'} <= known_types.keys()
            for type_name, info in known_types.items():
                if info['discriminator']:
                    description = call('describe_model', typeName=type_name)
                    assert description['example']['$type'] == info['discriminator']
                    assert any(prop['name'] == 'width' for prop in description['properties'])
            table_model = call('describe_model', typeName='TableObject')
            assert any(prop['name'] == 'rows' and prop['description'] for prop in table_model['properties'])
            enums = call('describe_model', typeName='BarcodeKind')
            assert len(enums['enumNames']) == len(enums['enumValues']) > 1
            call('describe_model', error=True, typeName='System.IO.File')
            assert send('ping')['result'] == {}
            assert send('unknown')['error']['code'] == -32601
            assert send('tools/call', dict(name='unknown'))['error']['code'] == -32602
            blank = call('create_template', name='中文AI模板')['content']
            model = json.loads(blank)
            assert model['name'] == '中文AI模板' and len(model['pages']) == 1
            edited = call('add_text', content=blank, bandName='Data1', name='AIText', text='患者姓名：[Fields.Name]',
                          left=5, top=8, width=60, height=10)['content']
            component = json.loads(edited)['pages'][0]['bands'][1]['components'][0]
            assert component['$type'] == 'text' and component['left'] == 5 and component['text'].startswith('患者姓名')
            inherited_model = json.loads(edited)
            inherited_model['pages'][0]['bands'][1]['components'][0].update(fontSize=14, bold=True)
            inherited_frx = call('convert_template', content=json.dumps(inherited_model), outputFormat='frx')['content']
            inherited_reopen = json.loads(call('convert_template', content=inherited_frx, inputFormat='frx')['content'])
            inherited_text = inherited_reopen['pages'][0]['bands'][1]['components'][0]
            assert inherited_text['fontFamily'] is None and inherited_text['italic'] is None
            assert inherited_text['fontSize'] == 14 and inherited_text['bold'] is True
            native_frx = '<Report><ReportPage><DataBand Height="100"><TextObject Name="NativeText" Font="Arial, 14pt, style=Bold" Width="100" Height="20" Text="native"/></DataBand></ReportPage></Report>'
            native_text = json.loads(call('convert_template', content=native_frx, inputFormat='frx')['content'])['pages'][0]['bands'][0]['components'][0]
            assert native_text['fontFamily'] == 'Arial' and native_text['fontSize'] == 14 and native_text['bold'] is True and native_text['italic'] is False
            patch = [dict(op='test', path='/name', value='中文AI模板'),
                     dict(op='replace', path='/pages/0/settings/width', value=80),
                     dict(op='replace', path='/pages/0/bands/1/components/0/text', value='AI批量编辑'),
                     dict(op='add', path='/pages/0/bands/1/components/-', value={
                         '$type': 'table', 'name': 'AITable', 'left': 0, 'top': 20, 'width': 60, 'height': 16,
                         'rows': [{'cells': [{'text': '项目'}, {'text': '金额'}]},
                                  {'cells': [{'expression': '[Fields.Name]'}, {'expression': '[Fields.Amount]'}]}]})]
            patched = call('edit_template', content=edited, operations=patch)['content']
            patched_model = json.loads(patched)
            assert patched_model['pages'][0]['settings']['width'] == 80
            patched_components = patched_model['pages'][0]['bands'][1]['components']
            assert patched_components[0]['text'] == 'AI批量编辑'
            assert patched_components[1]['rows'][1]['cells'][1]['expression'] == '[Fields.Amount]'
            assert call('validate_template', content=patched)['validated']
            preview = call('preview_template', content=patched)
            assert preview['mode'] == 'design' and preview['pageCount'] == 1
            assert preview['pages'][0]['width'] == 80
            assert 'AI批量编辑' in html.unescape(preview['html'])
            assert '[Fields.Amount]' in html.unescape(preview['html']) and '<table' in preview['html']
            assert 'Content-Security-Policy' in preview['html']
            script_model = json.loads(patched)
            script_model['scriptCode'] = 'throw new System.Exception("MCP_SCRIPT_MUST_NOT_RUN");'
            assert call('preview_template', content=json.dumps(script_model))['pageCount'] == 1
            image_model = json.loads(blank)
            image_model['pages'][0]['bands'][1]['components'] = [dict(
                **{'$type': 'picture'}, name='LocalImage', source='C:/not-authorized.png', width=10, height=10)]
            call('preview_template', error=True, content=json.dumps(image_model))
            invalid_model = json.loads(patched)
            invalid_model['pages'][0]['settings']['width'] = -1
            invalid_content = json.dumps(invalid_model)
            validation = call('validate_template', content=invalid_content)
            assert not validation['validated'] and any(issue['code'] == 'PAGE_SIZE_INVALID' for issue in validation['issues'])
            call('save_template', error=True, content=invalid_content, fileName='invalid-layout.json')
            assert not pathlib.Path(directory, 'invalid-layout.json').exists()
            call('preview_template', error=True, content=invalid_content)
            for format in ['xml', 'frx']:
                converted = call('convert_template', content=patched, outputFormat=format)['content']
                restored = json.loads(call('convert_template', content=converted, inputFormat=format)['content'])
                assert restored['pages'][0]['bands'][1]['components'][1]['rows'][1]['cells'][1]['expression'] == '[Fields.Amount]'
            removed = call('edit_template', content=patched, operations=[dict(op='remove', path='/pages/0/bands/1/components/0')])['content']
            assert len(json.loads(removed)['pages'][0]['bands'][1]['components']) == 1
            for invalid in [
                [], [dict(op='test', path='/name', value='错误旧值')],
                [dict(op='replace', path='/name', value='先修改'), dict(op='test', path='/name', value='检查失败')],
                [dict(op='replace', path='/typo', value='拒绝拼错')],
                [dict(op='replace', path='/pages/01/name', value='拒绝前导零')],
                [dict(op='replace', path='/pages/0/name~2', value='拒绝转义')],
                [dict(op='replace', path='', value={})],
                [dict(op='move', path='/name', value='拒绝未支持操作')],
                [dict(op='replace', path='/name')],
                [dict(op='add', path='/pages/9', value={})],
                [dict(op='replace', path='/maxPages', value=-1)],
            ]:
                call('edit_template', error=True, content=edited, operations=invalid)
            assert call('convert_template', content=edited)['content'] == edited
            for format in ['json', 'xml', 'frx']:
                converted = call('convert_template', content=edited, outputFormat=format)['content']
                restored = call('convert_template', content=converted, inputFormat=format)['content']
                assert json.loads(restored)['pages'][0]['bands'][1]['components'][0]['text'] == component['text']
                filename = 'ai.' + format
                assert call('save_template', content=edited, fileName=filename, outputFormat=format)['saved']
                assert pathlib.Path(directory, filename).exists()
                reopened = call('read_template', fileName=filename)['content']
                assert json.loads(reopened)['pages'][0]['bands'][1]['components'][0]['text'] == component['text']
                previous = pathlib.Path(directory, filename).read_bytes()
                call('save_template', error=True, content=blank, fileName=filename, outputFormat=format)
                assert pathlib.Path(directory, filename).read_bytes() == previous
                original_snapshot = call('read_template', fileName=filename)
                assert original_snapshot['sha256'].lower() == hashlib.sha256(previous).hexdigest()
                updated = call('save_template', content=blank, fileName=filename, outputFormat=format,
                               expectedSha256=original_snapshot['sha256'])
                assert updated['sha256'] != original_snapshot['sha256']
                after_update = pathlib.Path(directory, filename).read_bytes()
                conflict = call('save_template', error=True, content=edited, fileName=filename, outputFormat=format,
                                expectedSha256=original_snapshot['sha256'])
                assert 'TEMPLATE_CONFLICT' in conflict['content'][0]['text']
                assert pathlib.Path(directory, filename).read_bytes() == after_update
                reopened_update = call('read_template', fileName=filename)
                assert reopened_update['sha256'] == updated['sha256']
                assert json.loads(reopened_update['content'])['pages'][0]['bands'][1]['components'] == []
                # 外部程序修改后的实际字节即使只是尾部空白变化，也必须令旧摘要失效。
                pathlib.Path(directory, filename).write_bytes(after_update + b'\n')
                call('save_template', error=True, content=edited, fileName=filename, outputFormat=format,
                     expectedSha256=updated['sha256'])
                assert pathlib.Path(directory, filename).read_bytes() == after_update + b'\n'
            for name in ['../escape.json', '..\\escape.json', 'C:escape.json']:
                call('save_template', error=True, content=blank, fileName=name)
            call('save_template', error=True, content='{bad', fileName='bad.json')
            assert not pathlib.Path(directory, 'bad.json').exists()
            call('save_template', error=True, content=blank, fileName='wrong.xml')
            call('save_template', error=True, content=blank, fileName='missing.json', expectedSha256='0' * 64)
            call('save_template', error=True, content=blank, fileName='missing.json', expectedSha256='bad')
            call('convert_template', error=True, content='{}', outputFormat='exe')
            call('create_template', error=True, unknown='field')
            call('create_template', error=True, name=42)
            call('add_text', error=True, content=edited, bandName='Data1', name='AIText', text='重复', left=0, top=0, width=1, height=1)
            call('add_text', error=True, content=blank, bandName='Data1', name='Invalid', text='无效尺寸', left=0, top=0, width=-1, height=1)
            call('add_text', error=True, content=blank, bandName='Missing', name='Invalid', text='无效带', left=0, top=0, width=1, height=1)
            assert send('ping')['result'] == {}
            for raw in ['{broken', 'x' * (8 * 1024 * 1024 + 1)]:
                process.stdin.write(raw + '\n')
                process.stdin.flush()
                rejection = json.loads(responses.get(timeout=30))
                assert rejection['id'] is None and rejection['error']['code'] == -32700
                assert send('ping')['result'] == {}
            for invalid in [[], dict(jsonrpc='2.0', id=[], method='ping'),
                            dict(jsonrpc='1.0', id=9000, method='ping'),
                            dict(jsonrpc='2.0', id=9000, method=42)]:
                process.stdin.write(json.dumps(invalid) + '\n')
                process.stdin.flush()
                rejection = json.loads(responses.get(timeout=30))
                assert rejection['error']['code'] == -32600
                assert send('ping')['result'] == {}
            process.stdin.buffer.write(b'\xff\n')
            process.stdin.buffer.flush()
            rejection = json.loads(responses.get(timeout=30))
            assert rejection['id'] is None and rejection['error']['code'] == -32700
            assert send('ping')['result'] == {}
            assert not list(pathlib.Path(directory).glob('*.tmp'))
            assert hashlib.sha256(DLL.read_bytes()).hexdigest() == binary_hash
            (artifacts / 'verification.json').write_text(json.dumps(dict(
                completedUtc=datetime.now(timezone.utc).isoformat(), dll=str(DLL), sha256=binary_hash,
                protocol='2025-11-25', tools=9, messages=count, passed=True,
                scope=['stdio handshake', 'model discovery and component examples', 'batch edit atomicity', 'table bindings', 'structural validation',
                       'design HTML rendering, literal expressions, no script execution',
                       'json/xml/frx roundtrip', 'save/reopen', 'guarded update', 'stale version rejection',
                       'external edit conflict', 'bounded request recovery', 'invalid UTF8 recovery', 'path rejection'],
                limitations=['no AI client UI', 'no visual acceptance', 'no HTTP'],
            ), ensure_ascii=False, indent=2), encoding='utf-8')
            print('MCP stdio：九工具、设计预览、模型发现、批量编辑、结构校验、三格式往返/版本更新/冲突保护、有界请求及错误恢复全部通过。')
        finally:
            process.stdin.close()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
            diagnostic = process.stderr.read()
            assert process.returncode == 0, diagnostic


if __name__ == '__main__':
    verify()
