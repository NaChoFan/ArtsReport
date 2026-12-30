const actions = document.querySelector('#actions');
const file = document.querySelector('#file');
const filename = document.querySelector('#filename');
const statusText = document.querySelector('#status');
const designer = document.querySelector('#designer');
const pages = document.querySelector('#pages');
const warning = '静默打印会直接提交到本机默认打印机。';
let template;
let editor;
let disconnected = false;

// 选择文件只读取正文和文件名，服务器不接收文件路径。
document.querySelector('#choose').onclick = () => file.click();

file.onchange = () => run(async () => {
  const selected = file.files[0];
  if (!selected) return;
  file.value = '';
  if (editor && await editor.hasChanges() && !confirm('放弃尚未保存的设计并切换文件？')) return;
  template = { fileName: selected.name, content: await selected.text() };
  filename.textContent = selected.name;
  designer.replaceChildren();
  editor = undefined;
  disconnected = false;
  designer.hidden = pages.hidden = true;
  statusText.textContent = '已选报表。' + warning;
});

document.querySelector('#design').onclick = () => run(async () => {
  pages.hidden = true;
  designer.hidden = false;
  if (!editor) {
    statusText.textContent = '正在加载设计器…';
    designer.innerHTML = await postReport('api/design', await originalTemplate());
    await connectDesigner(designer.querySelector('iframe'));
  }
  statusText.textContent = '在设计器中保存文件。预览和打印使用当前设计。';
});

document.querySelector('#preview').onclick = () => run(showPreview);

document.querySelector('#print').onclick = () => run(async () => {
  await showPreview();
  pages.contentWindow.print();
});

document.querySelector('#silentPrint').onclick = () => run(async () => {
  statusText.textContent = '正在提交到本机默认打印机…';
  statusText.textContent = await postReport('api/print');
});

// 宿主按钮要读取未保存的草稿，等设计器载入模板后才启用。意外重载时禁止沿用旧稿打印。
async function connectDesigner(frame) {
  let timer;
  try {
    await new Promise((resolve, reject) => {
      timer = setTimeout(() => reject(new Error('加载设计器超时，请重试。')), 60000);
      frame.onload = () => {
        const ready = frame.contentWindow.artsReportSessionReady;
        if (!ready) return reject(new Error('设计器不可用，请重试。'));
        ready.then(resolve, reject);
      };
    });
    editor = frame.contentWindow.artsReportHost;
    disconnected = false;
    frame.onload = () => {
      if (!frame.isConnected) return;
      editor = undefined;
      disconnected = true;
      designer.hidden = true;
      statusText.textContent = '设计器已重载，未保存的修改可能已丢失。请点击“设计”重新打开原稿或选择文件。';
    };
  } catch (error) {
    designer.replaceChildren();
    throw error;
  } finally {
    clearTimeout(timer);
  }
}

async function showPreview() {
  pages.hidden = true;
  const html = await postReport('api/preview');
  designer.hidden = true;
  pages.hidden = false;
  const loaded = new Promise(resolve => pages.onload = resolve);
  pages.srcdoc = html;
  await loaded;
  statusText.textContent = warning;
}

async function currentTemplate() {
  if (disconnected) throw new Error('设计器已重载，请先重新打开并核对模板。');
  if (!editor) return originalTemplate();
  const fileName = 'report.artsreport.json';
  return { fileName, content: await editor.export(fileName) };
}

async function originalTemplate() {
  if (template) return template;
  const response = await fetch('hello.artsreport.json', { signal: AbortSignal.timeout(30000), mode: 'same-origin', redirect: 'error' });
  if (!response.ok) throw new Error('找不到示例模板。');
  template = { fileName: filename.textContent, content: await response.text() };
  return template;
}

async function postReport(url, source) {
  const response = await fetch(url, {
    method: 'POST', mode: 'same-origin', redirect: 'error',
    signal: url === 'api/print' ? undefined : AbortSignal.timeout(30000),
    headers: { 'Content-Type': 'application/json', 'X-ArtsReport-Demo': '1' },
    body: JSON.stringify(source ?? await currentTemplate())
  });
  if (!response.ok) throw new Error(await response.json().catch(() => '请求失败，请检查本机服务。'));
  return response.text();
}

async function run(action) {
  actions.disabled = true;
  try {
    await action();
  } catch (error) {
    statusText.textContent = error.message;
  } finally {
    actions.disabled = false;
  }
}
