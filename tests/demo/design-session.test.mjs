import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
const source = await readFile(new URL('../../demo/Web/wwwroot/design-session.js', import.meta.url), 'utf8');
const html = await readFile(new URL('../../demo/Web/wwwroot/design-session.html', import.meta.url), 'utf8');
const { DesignSessionViewModel, bindDesignSession } = await import(`data:text/javascript;base64,${Buffer.from(source).toString('base64')}`);
const id = '0123456789abcdef0123456789abcdef';
const template = { content: '{"name":"当前模板"}', fileName: 'report.artsreport.json' };
const tick = () => new Promise(resolve => setImmediate(resolve));

test('设计入口只加载专用脚本，页面不包含旧销售单或Gallery入口', () => {
  assert.match(html, /src="\/design-session\.js"/);
  assert.doesNotMatch(html, /src="\/?app\.js"|销售发货单|id="sample"|id="viewer"/);
  assert.match(html, /id="designer"/);
});
test('启动直接把当前会话模板交给设计器，就绪前不能应用', async () => {
  const calls = []; let ready;
  const model = new DesignSessionViewModel(id, {
    async loadTemplate(value) { calls.push(['load', value]); return template; },
    async openDesigner(value) { calls.push(['open', value]); await new Promise(resolve => { ready = resolve; }); },
    async exportTemplate(name) { calls.push(['export', name]); return 'edited'; },
    async submitTemplate(value, body) { calls.push(['submit', value, body]); },
  });
  const pending = model.initialize(); await tick(); assert.equal(model.phase, 'loading'); await model.apply(); assert.equal(calls.length, 2);
  ready(); await pending; assert.equal(model.phase, 'ready'); await model.apply(); await model.apply();
  assert.equal(model.phase, 'applied'); assert.deepEqual(calls[1], ['open', template]);
  assert.deepEqual(calls.at(-1), ['submit', id, { content: 'edited', fileName: template.fileName }]);
  assert.equal(calls.filter(call => call[0] === 'submit').length, 1);
});
test('会话缺失或资源失败明确报错，不进入其他示例', async () => {
  let loaded = false;
  const invalid = new DesignSessionViewModel(null, { loadTemplate() { loaded = true; } });
  await invalid.initialize(); assert.equal(invalid.phase, 'error'); assert.equal(loaded, false);
  const missing = new DesignSessionViewModel(id, { loadTemplate: async () => template, openDesigner: async () => { throw new Error('设计器资源不完整'); } });
  await missing.initialize(); assert.equal(missing.phase, 'error'); assert.match(missing.error, /资源不完整/);
});
test('提交失败可重试，不能误报应用成功', async () => {
  let fail = true;
  const model = new DesignSessionViewModel(id, { loadTemplate: async () => template, openDesigner: async () => {}, exportTemplate: async () => 'edited', submitTemplate: async () => { if (fail) throw new Error('拒绝'); } });
  await model.initialize(); await model.apply(); assert.equal(model.phase, 'ready'); assert.match(model.error, /拒绝/);
  fail = false; await model.apply(); assert.equal(model.phase, 'applied');
});
test('真实页面绑定请求会话和designer，完全不经过app.js或Gallery API', async () => {
  const calls = []; const frame = new EventTarget();
  frame.contentWindow = { artsReportHost: { ready: Promise.resolve(), open: async (...args) => { calls.push(['open', ...args]); return true; }, export: async () => 'edited' } };
  Object.defineProperty(frame, 'src', { set(value) { calls.push(['frame', value]); queueMicrotask(() => frame.dispatchEvent(new Event('load'))); } });
  const nodes = new Map(['status','apply','retry','loading','error'].map(key => [key, {}])); nodes.set('designer', frame);
  const document = { getElementById: key => nodes.get(key) };
  const fetcher = async (url, options) => {
    calls.push(['fetch', url, options?.method || 'GET']);
    return { ok: true, json: async () => template, text: async () => '<script src="host-bridge.js"></script>' };
  };
  const model = bindDesignSession(document, { search: `?session=${id}` }, fetcher);
  await tick(); await tick(); assert.equal(model.phase, 'ready'); assert.equal(nodes.get('apply').disabled, false); assert.equal(frame.hidden, false);
  assert.deepEqual(calls.filter(call => call[0] === 'fetch').map(call => call[1]), [`/api/design-sessions/${id}`, '/designer/']);
  assert.deepEqual(calls.find(call => call[0] === 'open'), ['open', template.content, template.fileName]);
  await nodes.get('apply').onclick(); assert.equal(model.phase, 'applied');
  assert.equal(calls.at(-1)[2], 'POST');
});
test('关闭和重新加载取消旧的等待，不把旧启动结果发布为就绪', async () => {
  const model = new DesignSessionViewModel(id, { loadTemplate: () => new Promise(() => {}) });
  const pending = model.initialize(); model.dispose(); await pending; assert.equal(model.phase, 'error'); assert.match(model.error, /已关闭/);
});
