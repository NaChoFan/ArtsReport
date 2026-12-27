import { fetchExampleCatalog, runExampleApi, submitServerPrintApi } from './api-client.js';
import { mountDesignerSession } from './designer-panel.js';

const byId = id => document.getElementById(id);

let allExamples = [];
let activeCategory = 'ALL';
let selectedExample = null;
let currentParameterValues = {};
let lastDownloadPayload = null;
let operationVersion = 0;
let previewBlobUrl = null;

/**
 * 初始化 Web 交互式 API 演示台：加载示例目录、渲染分类过滤与导航列表并选中首个示例。
 */
export async function initializePlayground() {
  bindStaticEvents();
  try {
    allExamples = await fetchExampleCatalog();
    byId('exampleCounter').textContent = `共 ${allExamples.length} 个可运行 API 场景`;
    renderCategoryChips();
    renderNavigationList();

    if (allExamples.length > 0) {
      selectExample(allExamples[0]);
    }
  } catch (error) {
    setStatus('error', `无法加载示例目录：${error.message || error}`);
  }
}

/**
 * 绑定搜索框、运行按钮、重置参数、下载产物与一键复制源码按钮事件。
 */
function bindStaticEvents() {
  byId('searchInput').addEventListener('input', () => renderNavigationList());
  byId('runExampleButton').addEventListener('click', () => executeSelectedExample());
  byId('resetParamsButton').addEventListener('click', () => resetCurrentParameters());
  byId('downloadButton').addEventListener('click', () => downloadLastOutput());
  byId('copySourceButton').addEventListener('click', () => copyCurrentSource());
}

/**
 * 渲染顶部分类筛选标签（全部 + 各业务分类）。
 */
function renderCategoryChips() {
  const container = byId('categoryFilters');
  container.innerHTML = '';

  const categories = [{ key: 'ALL', label: '全部' }];
  const seen = new Set();
  for (const item of allExamples) {
    if (!seen.has(item.category)) {
      seen.add(item.category);
      categories.push({ key: item.category, label: item.categoryDisplayName });
    }
  }

  for (const category of categories) {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = `chip${category.key === activeCategory ? ' active' : ''}`;
    button.textContent = category.label;
    button.addEventListener('click', () => {
      activeCategory = category.key;
      renderCategoryChips();
      renderNavigationList();
    });
    container.appendChild(button);
  }
}

/**
 * 根据当前分类与搜索关键词过滤并分组渲染左侧导航列表。
 */
function renderNavigationList() {
  const nav = byId('exampleNav');
  nav.innerHTML = '';

  const keyword = (byId('searchInput').value || '').trim().toLowerCase();
  const filtered = allExamples.filter(item => {
    if (activeCategory !== 'ALL' && item.category !== activeCategory) {
      return false;
    }
    if (!keyword) {
      return true;
    }
    const haystack = [
      item.title,
      item.categoryDisplayName,
      item.apiSignature,
      item.summary,
      item.defaultFileName || '',
      item.sourceFileDisplayName
    ]
      .join(' ')
      .toLowerCase();
    return haystack.includes(keyword);
  });

  if (filtered.length === 0) {
    const empty = document.createElement('p');
    empty.className = 'muted';
    empty.style.padding = '12px 8px';
    empty.textContent = '没有匹配的示例，请尝试更换搜索词或切换“全部”分类。';
    nav.appendChild(empty);
    return;
  }

  const groups = new Map();
  for (const item of filtered) {
    if (!groups.has(item.categoryDisplayName)) {
      groups.set(item.categoryDisplayName, []);
    }
    groups.get(item.categoryDisplayName).push(item);
  }

  for (const [groupName, items] of groups.entries()) {
    const groupElement = document.createElement('div');
    groupElement.className = 'nav-group';

    const titleElement = document.createElement('div');
    titleElement.className = 'nav-group-title';
    titleElement.textContent = `${groupName} (${items.length})`;
    groupElement.appendChild(titleElement);

    for (const item of items) {
      const button = document.createElement('button');
      button.type = 'button';
      button.className = `nav-item${selectedExample?.id === item.id ? ' active' : ''}`;
      button.dataset.exampleId = item.id;

      const label = document.createElement('span');
      label.textContent = item.title;
      button.appendChild(label);

      const sub = document.createElement('span');
      sub.className = 'nav-item-sub';
      sub.textContent = item.defaultFileName || item.id;
      button.appendChild(sub);

      button.addEventListener('click', () => selectExample(item));
      groupElement.appendChild(button);
    }

    nav.appendChild(groupElement);
  }
}

/**
 * 选中一个示例并更新右侧方法概览、参数表和源码面板；此操作绝不自动触发执行或打印副作用。
 * @param {object} example 被选中的示例元数据对象。
 */
export function selectExample(example) {
  operationVersion++;
  selectedExample = example;
  currentParameterValues = {};
  for (const param of example.parameters || []) {
    currentParameterValues[param.name] = param.defaultValue;
  }

  byId('categoryBadge').textContent = example.categoryDisplayName;
  byId('exampleTitle').textContent = example.title;
  byId('apiSignature').textContent = example.apiSignature;
  byId('exampleSummary').textContent = example.summary;
  byId('exampleEffect').textContent = example.expectedEffect;
  byId('sourceFileLabel').textContent = `真实编译文件：${example.sourceFileDisplayName}`;
  byId('sourceCode').textContent = example.sourceCode;

  const runButton = byId('runExampleButton');
  runButton.disabled = false;
  runButton.textContent =
    example.interactionMode === 'designer'
      ? '打开 WASM 设计器'
      : example.interactionMode === 'print'
        ? '确认并提交服务端打印…'
        : '运行示例';

  byId('resetParamsButton').hidden = (example.parameters || []).length === 0;

  renderParameterTable(example);
  clearResultStage();
  setStatus('idle', '已就绪。可按需修改上方参数后点击“运行示例”观察实际输出。');

  for (const itemButton of document.querySelectorAll('.nav-item')) {
    itemButton.classList.toggle('active', itemButton.dataset.exampleId === example.id);
  }
}

/**
 * 渲染参数说明表与对应的在线输入控件。
 * @param {object} example 当前示例元数据。
 */
function renderParameterTable(example) {
  const container = byId('paramsContainer');
  container.innerHTML = '';

  const parameters = example.parameters || [];
  if (parameters.length === 0) {
    const info = document.createElement('div');
    info.className = 'empty-params';
    info.textContent = '该方法无需额外业务输入参数（仅接收可选 CancellationToken），点击“运行示例”即可直接体验调用效果。';
    container.appendChild(info);
    return;
  }

  const table = document.createElement('table');
  table.className = 'params-table';
  table.innerHTML = `
    <thead>
      <tr>
        <th style="width: 19%">参数名</th>
        <th style="width: 12%">C# 类型</th>
        <th style="width: 35%">用途与取值约束</th>
        <th style="width: 34%">在线试调值</th>
      </tr>
    </thead>
    <tbody></tbody>
  `;

  const tbody = table.querySelector('tbody');
  for (const param of parameters) {
    const tr = document.createElement('tr');

    const nameCell = document.createElement('td');
    nameCell.innerHTML = `
      <div><span class="param-name">${escapeHtml(param.name)}</span>
      <span class="param-req ${param.required ? 'required' : 'optional'}">${param.required ? '必填' : '可选'}</span></div>
      <div class="muted">${escapeHtml(param.displayName)}</div>
    `;

    const typeCell = document.createElement('td');
    typeCell.innerHTML = `<span class="param-type">${escapeHtml(param.typeName)}</span>`;

    const descCell = document.createElement('td');
    descCell.textContent = param.description;

    const inputCell = document.createElement('td');
    inputCell.appendChild(createParameterEditor(param));

    tr.append(nameCell, typeCell, descCell, inputCell);
    tbody.appendChild(tr);
  }

  container.appendChild(table);
}

/**
 * 根据参数控件类型创建对应的交互输入组件并双向同步到 currentParameterValues。
 * @param {object} param 单个参数规格。
 * @returns {HTMLElement} 输入控件元素。
 */
function createParameterEditor(param) {
  const currentValue = currentParameterValues[param.name] ?? param.defaultValue;

  if (param.kind === 'Boolean') {
    const label = document.createElement('label');
    label.className = 'param-check';
    const checkbox = document.createElement('input');
    checkbox.type = 'checkbox';
    checkbox.checked = String(currentValue).toLowerCase() === 'true';
    checkbox.disabled = !param.isEditable;
    const text = document.createElement('span');
    text.textContent = checkbox.checked ? 'true（启用）' : 'false（关闭）';
    checkbox.addEventListener('change', () => {
      currentParameterValues[param.name] = String(checkbox.checked);
      text.textContent = checkbox.checked ? 'true（启用）' : 'false（关闭）';
    });
    label.append(checkbox, text);
    return label;
  }

  if (param.kind === 'Choice' && Array.isArray(param.allowedValues) && param.allowedValues.length > 0) {
    const select = document.createElement('select');
    select.className = 'param-select';
    select.disabled = !param.isEditable;
    for (const optionValue of param.allowedValues) {
      const option = document.createElement('option');
      option.value = optionValue;
      option.textContent = optionValue;
      option.selected = optionValue === currentValue;
      select.appendChild(option);
    }
    select.addEventListener('change', () => {
      currentParameterValues[param.name] = select.value;
    });
    return select;
  }

  if (param.kind === 'MultilineText') {
    const textarea = document.createElement('textarea');
    textarea.className = 'param-textarea';
    textarea.value = currentValue;
    textarea.disabled = !param.isEditable;
    textarea.addEventListener('input', () => {
      currentParameterValues[param.name] = textarea.value;
    });
    return textarea;
  }

  const input = document.createElement('input');
  input.className = 'param-input';
  input.type = param.kind === 'Integer' || param.kind === 'Decimal' ? 'number' : 'text';
  if (param.kind === 'Decimal') {
    input.step = 'any';
  }
  input.value = currentValue;
  input.disabled = !param.isEditable;
  input.addEventListener('input', () => {
    currentParameterValues[param.name] = input.value;
  });
  return input;
}

/**
 * 将当前示例的参数全部恢复为默认值并重新渲染表单。
 */
function resetCurrentParameters() {
  if (!selectedExample) {
    return;
  }

  currentParameterValues = {};
  for (const param of selectedExample.parameters || []) {
    currentParameterValues[param.name] = param.defaultValue;
  }
  renderParameterTable(selectedExample);
  setStatus('idle', '已恢复为默认参数。');
}

/**
 * 执行当前选中的示例（自动区分标准示例接口、嵌入式 WASM 设计器与二次确认打印）。
 */
export async function executeSelectedExample() {
  if (!selectedExample) {
    return;
  }

  const currentVersion = ++operationVersion;
  const example = selectedExample;
  clearResultStage();

  if (example.interactionMode === 'print') {
    const confirmed = confirm('向 Web 服务所在机器的默认打印机提交一份示例报表？（不会打印到浏览器客户端本机）');
    if (!confirmed) {
      setStatus('idle', '已取消服务端打印，未向服务器发送打印请求。');
      return;
    }

    setRunning(true, '正在向服务端默认队列提交打印任务…');
    try {
      const message = await submitServerPrintApi();
      if (currentVersion !== operationVersion) {
        return;
      }
      setStatus('success', '服务端打印接口调用完成。');
      showLog(message);
    } catch (error) {
      if (currentVersion === operationVersion) {
        setStatus('error', error.message || String(error));
      }
    } finally {
      if (currentVersion === operationVersion) {
        setRunning(false);
      }
    }
    return;
  }

  if (example.interactionMode === 'designer') {
    setRunning(true, '正在加载 WASM 报表设计器与服务端可编辑模板…');
    byId('previewStage').hidden = false;
    byId('designerPanel').hidden = false;

    try {
      const template = await mountDesignerSession({
        frame: byId('designerFrame'),
        isCurrent: () => currentVersion === operationVersion,
        onSaved: message => {
          setStatus('success', message);
          showLog(message);
        },
        onError: error => setStatus('error', `保存失败：${error.message || error}`)
      });

      if (currentVersion !== operationVersion) {
        return;
      }

      setStatus('success', 'WASM 设计器已就绪：点击工具栏“保存”会原子落盘至服务端 ReportTemp。');
      showLog(`模板编号：${template.templateId}\n服务端存储路径：${template.path}`);
    } catch (error) {
      if (currentVersion === operationVersion) {
        byId('designerPanel').hidden = true;
        setStatus('error', error.message || String(error));
      }
    } finally {
      if (currentVersion === operationVersion) {
        setRunning(false);
      }
    }
    return;
  }

  setRunning(true, '正在调用服务端报表引擎执行当前示例…');
  try {
    const response = await runExampleApi(example.id, currentParameterValues);
    if (currentVersion !== operationVersion) {
      return;
    }

    renderExecutionResult(response);
  } catch (error) {
    if (currentVersion === operationVersion) {
      setStatus('error', error.message || String(error));
    }
  } finally {
    if (currentVersion === operationVersion) {
      setRunning(false);
    }
  }
}

/**
 * 渲染标准接口返回的执行结果：按 MIME 类型展示 HTML 预览、交互查看器、PNG 图像、日志或下载按钮。
 * @param {object} response 服务端返回的 ExampleRunResponseDto。
 */
function renderExecutionResult(response) {
  setStatus('success', response.summary, response.elapsedMilliseconds);

  if (response.detailLog) {
    showLog(response.detailLog);
  }

  if (response.base64Content && response.outputFileName) {
    lastDownloadPayload = {
      base64: response.base64Content,
      fileName: response.outputFileName,
      contentType: response.contentType || 'application/octet-stream'
    };
    const downloadButton = byId('downloadButton');
    downloadButton.hidden = false;
    downloadButton.textContent = `下载生成文件（${response.outputFileName}）`;
  }

  const stage = byId('previewStage');

  if (response.htmlPreview) {
    stage.hidden = false;
    if (response.isInteractiveViewer) {
      const viewerFrame = byId('interactiveViewerFrame');
      viewerFrame.srcdoc = response.htmlPreview;
      viewerFrame.hidden = false;
    } else {
      const staticFrame = byId('staticPreviewFrame');
      const blob = new Blob([response.htmlPreview], { type: 'text/html; charset=utf-8' });
      if (previewBlobUrl) {
        URL.revokeObjectURL(previewBlobUrl);
      }
      previewBlobUrl = URL.createObjectURL(blob);
      staticFrame.src = previewBlobUrl;
      staticFrame.hidden = false;
    }
    return;
  }

  if (response.base64Content && typeof response.contentType === 'string' && response.contentType.startsWith('image/')) {
    stage.hidden = false;
    const imgBox = byId('imagePreviewBox');
    const img = byId('imagePreview');
    img.src = `data:${response.contentType};base64,${response.base64Content}`;
    imgBox.hidden = false;
  }
}

/**
 * 触发浏览器下载最近一次生成的二进制或文本产物。
 */
function downloadLastOutput() {
  if (!lastDownloadPayload) {
    return;
  }

  const binary = atob(lastDownloadPayload.base64);
  const bytes = new Uint8Array(binary.length);
  for (let index = 0; index < binary.length; index++) {
    bytes[index] = binary.charCodeAt(index);
  }

  const blob = new Blob([bytes], { type: lastDownloadPayload.contentType });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = lastDownloadPayload.fileName;
  link.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/**
 * 一键复制当前展示的真实 C# 源码到剪贴板，并在按钮上给出明确反馈。
 */
async function copyCurrentSource() {
  const code = byId('sourceCode').textContent || '';
  if (!code) {
    return;
  }

  const button = byId('copySourceButton');
  try {
    await navigator.clipboard.writeText(code);
    button.textContent = '已复制源码';
    setTimeout(() => {
      button.textContent = '一键复制代码';
    }, 1800);
  } catch {
    button.textContent = '复制失败，请手动选中';
    setTimeout(() => {
      button.textContent = '一键复制代码';
    }, 2000);
  }
}

/**
 * 清空结果预览区域、下载状态与日志框。
 */
function clearResultStage() {
  lastDownloadPayload = null;
  byId('downloadButton').hidden = true;
  byId('previewStage').hidden = true;
  byId('staticPreviewFrame').hidden = true;
  byId('interactiveViewerFrame').hidden = true;
  byId('imagePreviewBox').hidden = true;
  byId('designerPanel').hidden = true;
  byId('resultLog').hidden = true;
  byId('resultLog').textContent = '';
  byId('elapsedText').textContent = '';
}

/**
 * 在日志面板展示多行结构化结果。
 * @param {string} text 日志内容。
 */
function showLog(text) {
  const logElement = byId('resultLog');
  logElement.textContent = text;
  logElement.hidden = false;
}

/**
 * 更新运行按钮禁用状态及运行中提示。
 * @param {boolean} running 是否处于运行中。
 * @param {string} [message] 运行中提示文案。
 */
function setRunning(running, message) {
  byId('runExampleButton').disabled = running;
  byId('resetParamsButton').disabled = running;
  if (running && message) {
    setStatus('running', message);
  }
}

/**
 * 更新结果状态徽章、耗时和说明文案。
 * @param {'idle' | 'running' | 'success' | 'error'} state 状态标识。
 * @param {string} message 展示给开发者的状态说明。
 * @param {number} [elapsedMs] 服务端耗时（毫秒）。
 */
function setStatus(state, message, elapsedMs) {
  const badge = byId('statusBadge');
  const labels = {
    idle: '待运行',
    running: '运行中',
    success: '执行成功',
    error: '执行失败'
  };
  badge.className = `status-pill status-${state}`;
  badge.textContent = labels[state] || state;
  byId('statusMessage').textContent = message;
  byId('elapsedText').textContent = typeof elapsedMs === 'number' ? `耗时 ${elapsedMs} ms` : '';
}

/**
 * 对插入 innerHTML 的纯文本进行 HTML 转义。
 * @param {string} text 原始字符串。
 * @returns {string} 安全转义后的字符串。
 */
function escapeHtml(text) {
  return String(text)
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}

if (typeof document !== 'undefined' && document.getElementById('exampleNav')) {
  initializePlayground();
}
