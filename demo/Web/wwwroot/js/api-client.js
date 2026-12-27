/**
 * Web 交互式演示台 HTTP API 客户端。
 * 所有 POST 写操作均携带同源自定义头 X-ArtsReport-Demo: 1，防止跨站请求触发保存或打印。
 */

const DEMO_HEADERS = {
  'Content-Type': 'application/json',
  'X-ArtsReport-Demo': '1'
};

/**
 * 校验 HTTP 响应状态码，失败时提取服务端返回的中文错误信息。
 * @param {Response} response Fetch 返回的响应对象。
 * @returns {Promise<Response>} 成功状态的响应对象。
 */
async function ensureOk(response) {
  if (response.ok) {
    return response;
  }

  const rawText = await response.text();
  let detail = rawText;
  try {
    const parsed = JSON.parse(rawText);
    if (parsed && typeof parsed.error === 'string') {
      detail = parsed.error;
    }
  } catch {
    // 非 JSON 响应直接展示原始错误正文。
  }

  throw new Error(`请求失败（HTTP ${response.status}）：${detail || '服务端未返回详情'}`);
}

/**
 * 获取全部示例的元数据、参数说明、预期效果与真实编译源码。
 * @returns {Promise<Array<object>>} 示例元数据数组。
 */
export async function fetchExampleCatalog() {
  const response = await ensureOk(await fetch('/api/examples'));
  return response.json();
}

/**
 * 按指定示例 ID 与在线参数执行示例并返回结构化结果。
 * @param {string} exampleId 示例唯一标识。
 * @param {Record<string, string>} parameters 用户填写或默认的参数字典。
 * @returns {Promise<object>} 包含摘要、日志、预览或 Base64 产物的响应对象。
 */
export async function runExampleApi(exampleId, parameters) {
  const response = await ensureOk(
    await fetch(`/api/examples/${encodeURIComponent(exampleId)}/run`, {
      method: 'POST',
      headers: DEMO_HEADERS,
      body: JSON.stringify({ parameters })
    })
  );
  return response.json();
}

/**
 * 请求服务端初始化或重新打开可编辑模板，返回模板编号、落盘路径及 JSON 正文。
 * @param {string | undefined} templateId 已保存的 32 位模板编号；为空时创建新副本。
 * @returns {Promise<{ templateId: string, path: string, content: string }>} 设计会话模板信息。
 */
export async function openDesignTemplateApi(templateId) {
  const response = await ensureOk(
    await fetch('/api/design', {
      method: 'POST',
      headers: DEMO_HEADERS,
      body: JSON.stringify({ templateId })
    })
  );
  return response.json();
}

/**
 * 将设计器提交的模板正文原子保存到服务端 ReportTemp 目录。
 * @param {string} content 模板 JSON 正文。
 * @param {string | undefined} templateId 目标模板编号；另存副本时传 undefined 由服务端签发新编号。
 * @returns {Promise<{ templateId: string, path: string }>} 服务端保存回执。
 */
export async function saveDesignTemplateApi(content, templateId) {
  const response = await ensureOk(
    await fetch('/api/save', {
      method: 'POST',
      headers: DEMO_HEADERS,
      body: JSON.stringify({ content, templateId })
    })
  );
  return response.json();
}

/**
 * 在用户明确确认后，向服务端默认打印队列提交示例报表。
 * @returns {Promise<string>} 服务端打印受理消息文本。
 */
export async function submitServerPrintApi() {
  const response = await ensureOk(
    await fetch('/api/print', {
      method: 'POST',
      headers: DEMO_HEADERS,
      body: JSON.stringify({ confirmed: true })
    })
  );
  return response.text();
}
