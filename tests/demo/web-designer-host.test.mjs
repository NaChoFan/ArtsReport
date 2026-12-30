import test from 'node:test';
import assert from 'node:assert/strict';
import vm from 'node:vm';
import { readFileSync } from 'node:fs';

const page = 'http://127.0.0.1:5188/erp/reports/';
const source = readFileSync(new URL('../../demo/Web/wwwroot/app.js', import.meta.url), 'utf8');
const next = () => new Promise(resolve => setImmediate(resolve));

// 使用真实按钮脚本，模拟 DOM、设计器就绪信号和业务响应。打印只记录浏览器调用。
function setup() {
  const timers = new Set(), requests = [], printed = [];
  const designer = {
    set innerHTML(markup) {
      assert.equal(markup, '<iframe></iframe>');
      this.replaceChildren();
      this.frame = { isConnected: true };
    },
    querySelector(selector) {
      assert.equal(selector, 'iframe');
      return this.frame;
    },
    replaceChildren() {
      if (this.frame) this.frame.isConnected = false;
      this.frame = undefined;
    }
  };
  const elements = {
    designer, filename: { textContent: 'hello.artsreport.json' },
    pages: { contentWindow: { print() { printed.push(elements.pages.srcdoc); } } }
  };
  const document = { querySelector: key => elements[key.slice(1)] ??= {} };
  const fetch = async (path, options) => {
    const url = new URL(path, page);
    assert.equal(url.origin, new URL(page).origin);
    assert.ok(url.pathname.startsWith('/erp/reports/'));
    assert.equal(options.mode, 'same-origin');
    assert.equal(options.redirect, 'error');
    assert.ok(!url.pathname.endsWith('/api/print'));
    if (!options.body) return { ok: true, text: async () => 'original' };
    assert.equal(options.headers['X-ArtsReport-Demo'], '1');
    const template = JSON.parse(options.body);
    requests.push({ path: url.pathname, ...template });
    return { ok: true, text: async () => path === 'api/design' ? '<iframe></iframe>' : template.content };
  };
  vm.runInNewContext(source, {
    document, fetch, AbortSignal, confirm: () => false,
    setTimeout(fn) { timers.add(fn); return fn; },
    clearTimeout(fn) { timers.delete(fn); }
  });
  function load(ready = Promise.resolve()) {
    const frame = designer.frame;
    frame.contentWindow = {
      artsReportSessionReady: ready,
      artsReportHost: { export: async () => 'draft', hasChanges: async () => true }
    };
    frame.onload();
    return frame;
  }
  return { elements, requests, printed, timers, load };
}

test('设计器超时或拒绝打开可以重试，始终使用所选文件及原文件名', async () => {
  const { elements, timers, requests, load } = setup();
  elements.file.files = [{ name: 'picked.frx', text: async () => 'user-template' }];
  await elements.file.onchange();
  const first = elements.design.onclick();
  await next();
  assert.equal(elements.actions.disabled, true);
  assert.equal(timers.size, 1);
  for (const timer of timers) timer();
  await first;
  assert.equal(elements.actions.disabled, false);
  assert.match(elements.status.textContent, /超时/);
  const second = elements.design.onclick();
  await next();
  load(Promise.reject(new Error('拒绝打开')));
  await second;
  assert.match(elements.status.textContent, /拒绝打开/);
  const retry = elements.design.onclick();
  await next();
  load();
  await retry;
  assert.equal(timers.size, 0);
  assert.equal(requests.length, 3);
  for (const sent of requests) {
    assert.deepEqual(sent, { path: '/erp/reports/api/design', fileName: 'picked.frx', content: 'user-template' });
  }
});

test('未保存的草稿用于宿主预览，打印只在当前预览加载后调用浏览器', async () => {
  const { elements, requests, printed, load } = setup();
  const opened = elements.design.onclick();
  await next();
  load();
  await opened;
  elements.file.files = [{ name: 'other.xml', text: async () => 'other-template' }];
  await elements.file.onchange();
  assert.equal(elements.filename.textContent, 'hello.artsreport.json');
  const print = elements.print.onclick();
  await next();
  assert.deepEqual(printed, []);
  assert.deepEqual(requests.at(-1), { path: '/erp/reports/api/preview', fileName: 'report.artsreport.json', content: 'draft' });
  elements.pages.onload();
  await print;
  assert.deepEqual(printed, ['draft']);
});

test('意外重载后暂停预览和打印，重新打开后忽略旧窗口的事件', async () => {
  const { elements, requests, printed, load } = setup();
  const opened = elements.design.onclick();
  await next();
  const stale = load();
  await opened;
  stale.onload();
  assert.equal(elements.designer.hidden, true);
  await elements.preview.onclick();
  await elements.print.onclick();
  assert.match(elements.status.textContent, /重新打开/);
  assert.equal(requests.length, 1);
  assert.deepEqual(printed, []);
  const retry = elements.design.onclick();
  await next();
  load();
  await retry;
  stale.onload();
  assert.equal(elements.designer.hidden, false);
  assert.deepEqual(requests[0], requests[1]);
});
