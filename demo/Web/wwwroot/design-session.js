// 原生设计窗口的专用入口。这里不加载 Gallery，也不映射销售单业务流程。
function abortable(operation, signal) {
  if (signal.aborted) return Promise.reject(signal.reason);
  return new Promise((resolve, reject) => {
    const abort = () => reject(signal.reason);
    signal.addEventListener('abort', abort, { once: true });
    Promise.resolve(operation).then(resolve, reject).finally(() => signal.removeEventListener('abort', abort));
  });
}
export class DesignSessionViewModel {
  constructor(sessionId, api, changed = () => {}) {
    this.sessionId = sessionId; this.api = api; this.changed = changed;
    this.phase = 'loading'; this.error = ''; this.template = null;
  }
  update(phase, error = '') { this.phase = phase; this.error = error; this.changed(); }
  async initialize() {
    this.controller?.abort(new Error('已重新加载设计会话。'));
    const controller = new AbortController(); this.controller = controller;
    this.update('loading');
    const timeout = setTimeout(() => controller.abort(new Error('设计器启动超时，请检查设计器资源后重新加载。')), 120000);
    try {
      if (!/^[a-f0-9]{32}$/i.test(this.sessionId || '')) throw new Error('缺少有效设计会话，请从“打开设计器”重新进入。');
      const template = await abortable(this.api.loadTemplate(this.sessionId, controller.signal), controller.signal);
      if (!template || typeof template.content !== 'string' || typeof template.fileName !== 'string') throw new Error('设计会话未返回有效模板。');
      await abortable(this.api.openDesigner(template, controller.signal), controller.signal);
      if (this.controller !== controller) return;
      this.template = template; this.update('ready');
    } catch (error) { if (this.controller === controller) this.update('error', error.message); }
    finally { clearTimeout(timeout); }
  }
  async apply() {
    if (this.phase !== 'ready') return;
    this.update('applying');
    try {
      const content = await this.api.exportTemplate(this.template.fileName);
      await this.api.submitTemplate(this.sessionId, { content, fileName: this.template.fileName });
      this.update('applied');
    } catch (error) { this.update('ready', `应用失败：${error.message}`); }
  }
  dispose() { this.controller?.abort(new Error('设计窗口已关闭。')); }
}
async function checked(response) {
  if (!response.ok) throw new Error(`请求失败（${response.status}）：${await response.text()}`);
  return response;
}
function frameLoaded(frame, signal) {
  return new Promise((resolve, reject) => {
    const cleanup = () => { frame.removeEventListener('load', loaded); signal.removeEventListener('abort', aborted); };
    const loaded = () => { cleanup(); resolve(); };
    const aborted = () => { cleanup(); reject(signal.reason); };
    if (signal.aborted) { reject(signal.reason); return; }
    frame.addEventListener('load', loaded, { once: true }); signal.addEventListener('abort', aborted, { once: true });
    frame.src = '/designer/';
  });
}
export function bindDesignSession(document, location, fetcher = fetch) {
  const frame = document.getElementById('designer');
  const api = {
    async loadTemplate(id, signal) { return (await checked(await fetcher(`/api/design-sessions/${encodeURIComponent(id)}`, { signal }))).json(); },
    async openDesigner(template, signal) {
      // 先检查真实设计器入口，缺资源时显示错误，不能回退成其他示例页面。
      const response = await checked(await fetcher('/designer/', { signal }));
      if (!(await response.text()).includes('host-bridge.js')) throw new Error('设计器资源不完整，请运行 demo/prepare-designer.ps1 后重试。');
      await frameLoaded(frame, signal);
      const bridge = frame.contentWindow.artsReportHost;
      if (!bridge?.ready) throw new Error('设计器桥接脚本没有加载。');
      await abortable(bridge.ready, signal);
      if (!await bridge.open(template.content, template.fileName)) throw new Error('设计器没有接受当前模板。');
    },
    exportTemplate(fileName) { return frame.contentWindow.artsReportHost.export(fileName); },
    async submitTemplate(id, template) {
      await checked(await fetcher(`/api/design-sessions/${encodeURIComponent(id)}`, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-ArtsReport-Demo': '1' }, body: JSON.stringify(template) }));
    },
  };
  const model = new DesignSessionViewModel(new URLSearchParams(location.search).get('session'), api, () => {
    const messages = { loading: '正在打开设计器…', ready: '编辑完成后点击“应用设计并返回”；关闭窗口不会应用。', applying: '正在应用设计…', applied: '设计已应用，正在返回原生窗口。', error: '设计器打开失败。' };
    document.getElementById('status').textContent = messages[model.phase];
    document.getElementById('apply').disabled = model.phase !== 'ready';
    document.getElementById('retry').hidden = model.phase !== 'error';
    document.getElementById('loading').hidden = model.phase !== 'loading';
    document.getElementById('error').hidden = !model.error;
    document.getElementById('error').textContent = model.error;
    frame.hidden = !['ready', 'applying', 'applied'].includes(model.phase);
  });
  document.getElementById('apply').onclick = () => model.apply();
  document.getElementById('retry').onclick = () => model.initialize();
  model.initialize();
  return model;
}
if (typeof document !== 'undefined') {
  const model = bindDesignSession(document, location);
  window.addEventListener('pagehide', () => model.dispose(), { once: true });
}
