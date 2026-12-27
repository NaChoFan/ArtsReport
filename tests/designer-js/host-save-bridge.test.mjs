import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';
import test from 'node:test';

function setup() {
    const posts = [], calls = [], timers = new Map();
    let serial = 0;
    const window = { chrome: { webview: { postMessage: value => posts.push(value) } } };
    const context = { window, crypto: { randomUUID: () => (++serial).toString(16).padStart(32, '0') },
        setTimeout: callback => { const id = serial; timers.set(id, () => { timers.delete(id); callback(); }); return id; }, clearTimeout: id => timers.delete(id) };
    vm.runInNewContext(fs.readFileSync('src/ArtsReport.Designer.WebAssembly/wwwroot/host-bridge.js', 'utf8'), context);
    const api = window.artsReportHost;
    api.attach({ invokeMethodAsync: async (...args) => { calls.push(args); return true; } });
    return { api, posts, calls, timers, crypto: context.crypto };
}
const session = 'a'.repeat(32);

test('内网浏览器没有 randomUUID 时仍可提交并确认当前设计会话', async () => {
    const { api, posts, crypto } = setup();
    delete crypto.randomUUID;
    crypto.getRandomValues = bytes => bytes.fill(15);
    await api.enableWebViewSaving(session);
    const result = api.save('template', false);
    assert.equal(posts[0].id, '0f'.repeat(16));
    api.finishSave(session, posts[0].id, 'saved');
    assert.equal(await result, 'saved');
});

test('模板数据通过单一原子入口配对，失败不降级旧open或另取scope', async () => {
    const { api, calls, posts } = setup();
    const data = '{"version":1,"dataSources":{}}';
    assert.equal(await api.openWithPreviewData('template', 'report.json', data), true);
    assert.equal(calls.length, 1);
    assert.deepEqual(Array.from(calls[0]), ['OpenHostTemplateWithPreviewDataAsync', 'template', 'report.json', data]);
    assert.equal(posts.length, 0);
    await assert.rejects(api.openWithPreviewData('template', 'report.json', {}));
    assert.equal(calls.length, 1);
    api.detach();
    await assert.rejects(api.openWithPreviewData('template', 'report.json', data), /关闭/);
});

test('预览数据显式交给唯一.NET入口，不走保存通道或改写模板', async () => {
    const { api, calls, posts } = setup();
    const body = '{"version":1,"dataSources":{"Rows":[]}}';
    assert.equal(await api.setPreviewData(body, session), true);
    assert.equal(calls.length, 1);
    assert.equal(calls[0][0], 'SetHostPreviewDataAsync');
    assert.equal(calls[0][1], session);
    assert.equal(calls[0][2], body);
    assert.equal(posts.length, 0);
    await api.revokePreviewData(session);
    assert.equal(calls[1][0], 'RevokeHostPreviewData');
});

test('预览数据拒绝非正文/超限输入，关闭后不得调用旧.NET实例', async () => {
    const { api, calls } = setup();
    await assert.rejects(api.setPreviewData({}), /无效/);
    await assert.rejects(api.setPreviewData('x'.repeat(1024 * 1024 + 1)), /过大/);
    await assert.rejects(api.setPreviewData('{}', 'old-scope'), /会话无效/);
    assert.equal(calls.length, 0);
    api.detach();
    await assert.rejects(api.setPreviewData('{}'), /关闭/);
    await api.revokePreviewData();
    assert.equal(calls.length, 0);
});

test('未配置宿主不改变独立浏览器保存入口', async () => {
    const { api, posts } = setup();
    await assert.rejects(api.save('{}', false), /未配置/);
    assert.equal(posts.length, 0);
});
test('非WebView2框架可配置原生消息传输，不增加另一套保存协议', async () => {
    const { api } = setup(); const received = [];
    await api.enableSaving(session, message => received.push(message));
    const saved = api.save('{}', false);
    assert.equal(received.length, 1); assert.equal(received[0].session, session);
    api.finishSave(session, received[0].id, 'saved', null); assert.equal(await saved, 'saved');
});
test('宿主保存等待精确会话和请求回执，ready不冒充保存成功', async () => {
    const { api, posts, calls } = setup();
    await api.enableWebViewSaving(session);
    assert.equal(calls[0][0], 'ConfigureHostSavingAsync');
    let completed = false;
    const saved = api.save('{"name":"草稿"}', false).then(status => { completed = true; return status; });
    assert.equal(posts[0].type, 'artsreport-save'); assert.equal(posts[0].copy, false);
    api.finishSave('b'.repeat(32), posts[0].id, 'saved', null);
    api.finishSave(session, 'f'.repeat(32), 'saved', null);
    await Promise.resolve(); assert.equal(completed, false);
    api.finishSave(session, posts[0].id, 'saved', null);
    assert.equal(await saved, 'saved');
});
test('本地副本与取消返回独立状态，不伪装宿主保存', async () => {
    const { api, posts } = setup(); await api.enableWebViewSaving(session);
    const copy = api.save('{}', true); assert.equal(posts[0].copy, true);
    api.finishSave(session, posts[0].id, 'copied', null); assert.equal(await copy, 'copied');
    const cancel = api.save('{}', true);
    api.finishSave(session, posts[1].id, 'cancelled', null); assert.equal(await cancel, 'cancelled');
});
test('保存失败可用新请求重试，旧回执不会完成新请求', async () => {
    const { api, posts } = setup(); await api.enableWebViewSaving(session);
    const first = api.save('{}', false);
    api.finishSave(session, posts[0].id, null, '模板校验失败'); await assert.rejects(first, /校验失败/);
    const second = api.save('{}', false);
    api.finishSave(session, posts[0].id, 'saved', null);
    api.finishSave(session, posts[1].id, 'saved', null); assert.equal(await second, 'saved');
});
test('超时和关闭清理待保存请求，清理后不能继续提交', async () => {
    const { api, timers } = setup(); await api.enableWebViewSaving(session);
    const timed = api.save('{}', false); [...timers.values()][0](); await assert.rejects(timed, /超时/);
    const pending = api.save('{}', false); api.detach(); await assert.rejects(pending, /已关闭/);
    assert.equal(timers.size, 0); await assert.rejects(api.save('{}', false), /未配置/);
});
test('拒绝未知回执和过大正文，关闭保存仍委托唯一状态方法', async () => {
    const { api, posts, calls } = setup(); await api.enableWebViewSaving(session);
    const pending = api.save('{}', false); api.finishSave(session, posts[0].id, 'ready', null);
    await assert.rejects(pending, /未知保存状态/);
    await assert.rejects(api.save('x'.repeat(16 * 1024 * 1024), false), /限制/);
    assert.equal(posts.length, 1);
    await api.requestSave(); assert.equal(calls.at(-1)[0], 'SaveHostTemplateAsync');
});

test('原生传输同步失败立即清理计时器，下一次保存可正常重试', async () => {
    const { api, timers } = setup();
    let rejectTransport = true;
    // 不依赖WebView窗口：模拟原生通道已关闭时同步抛错，而非等120秒超时。
    await api.enableSaving(session, message => {
        if (rejectTransport) throw new Error('原生通道已关闭');
        api.finishSave(session, message.id, 'saved', null);
    });
    await assert.rejects(api.save('{}', false), /原生通道已关闭/);
    assert.equal(timers.size, 0);
    rejectTransport = false;
    assert.equal(await api.save('{}', false), 'saved');
    assert.equal(timers.size, 0);
});

test('关闭时同时拒绝保存和副本的所有等待，迟到回执不能复活请求', async () => {
    const { api, posts, timers } = setup();
    await api.enableWebViewSaving(session);
    const save = api.save('{"draft":1}', false);
    const copy = api.save('{"draft":2}', true);
    // 先登记拒绝观察，避免关闭同时拒绝多个Promise造成测试自身未处理异常。
    const saveClosed = assert.rejects(save, /设计器已关闭/);
    const copyClosed = assert.rejects(copy, /设计器已关闭/);
    api.detach();
    api.finishSave(session, posts[0].id, 'saved', null);
    api.finishSave(session, posts[1].id, 'copied', null);
    await Promise.all([saveClosed, copyClosed]);
    assert.equal(timers.size, 0);
    await assert.rejects(api.requestSave(), /未配置/);
});

test('宿主拒绝回执优先于成功状态，重复成功回执不能改变失败事实', async () => {
    const { api, posts, timers } = setup();
    await api.enableWebViewSaving(session);
    const save = api.save('{}', false);
    api.finishSave(session, posts[0].id, 'saved', '宿主校验失败');
    api.finishSave(session, posts[0].id, 'saved', null);
    await assert.rejects(save, /宿主校验失败/);
    assert.equal(timers.size, 0);
});


test('保存回执携带真实文件路径，旧会话和失败回执不能伪造路径',async()=>{
 const code=fs.readFileSync(new URL('../../src/ArtsReport.Designer.WebAssembly/wwwroot/host-bridge.js',import.meta.url),'utf8');
 const context={window:{},crypto:{randomUUID:()=> '12345678-1234-1234-1234-123456789abc'},setTimeout,clearTimeout};
 vm.runInNewContext(code,context);
 const bridge=context.window.artsReportHost;
 bridge.attach({invokeMethodAsync:async()=>true});let sent;
 await bridge.enableSaving('a'.repeat(32),message=>sent=message);
 const pending=bridge.save('{}',false);
 bridge.finishSave('b'.repeat(32),sent.id,'saved',null,'wrong.json');
 assert.equal(bridge.getSavedPath(),null);
 bridge.finishSave('a'.repeat(32),sent.id,'saved',null,'ReportTemp/report.json');
 assert.equal(await pending,'saved');assert.equal(bridge.getSavedPath(),'ReportTemp/report.json');
});
