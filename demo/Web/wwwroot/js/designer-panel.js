import { openDesignTemplateApi, saveDesignTemplateApi } from './api-client.js';

const STORAGE_KEY = 'artsReport.templateId';
const DESIGNER_TIMEOUT_MS = 120000;

/**
 * 为异步等待附加超时保护，避免设计器 WASM 资源缺失时界面无限挂起。
 * @param {Promise<unknown>} promise 待等待的异步任务。
 * @returns {Promise<unknown>} 原任务结果。
 */
async function waitWithTimeout(promise) {
  let timerId;
  try {
    return await Promise.race([
      promise,
      new Promise((_, reject) => {
        timerId = setTimeout(
          () => reject(new Error('设计器加载超时，请确认已运行 demo/prepare-designer.ps1 准备完整 WASM 资源。')),
          DESIGNER_TIMEOUT_MS
        );
      })
    ]);
  } finally {
    clearTimeout(timerId);
  }
}

/**
 * 在指定 iframe 中加载唯一一套 WASM 报表设计器，并将保存回执严格绑定到当前模板编号与操作版本号。
 * 切换示例后，旧设计实例的晚到保存仍回传给原会话，不会污染当前界面状态或新模板编号。
 *
 * @param {object} options 设计器宿主回调与 DOM 引用。
 * @param {HTMLIFrameElement} options.frame 设计器 iframe 元素。
 * @param {() => boolean} options.isCurrent 校验本次打开操作是否仍为当前活动视图。
 * @param {(message: string) => void} options.onSaved 保存成功后通知界面更新。
 * @param {(error: unknown) => void} options.onError 保存失败时通知界面提示。
 * @returns {Promise<{ templateId: string, path: string }>} 本次打开的服务端模板信息。
 */
export async function mountDesignerSession({ frame, isCurrent, onSaved, onError }) {
  const previousTemplateId = globalThis.localStorage?.getItem(STORAGE_KEY) || undefined;
  const template = await openDesignTemplateApi(previousTemplateId);
  if (!isCurrent()) {
    return template;
  }

  const boundTemplateId = template.templateId;
  globalThis.localStorage?.setItem(STORAGE_KEY, boundTemplateId);

  const iframeLoaded = new Promise((resolve, reject) => {
    frame.onload = resolve;
    frame.onerror = () => reject(new Error('设计器静态资源加载失败。'));
  });
  frame.src = '/designer/';
  await waitWithTimeout(iframeLoaded);

  const hostBridge = frame.contentWindow?.artsReportHost;
  if (!hostBridge) {
    throw new Error('设计器桥接脚本缺失，请先构建设计器资源。');
  }

  await waitWithTimeout(hostBridge.ready);
  if (!isCurrent()) {
    return template;
  }

  const accepted = await hostBridge.open(template.content, 'report.artsreport.json');
  if (accepted !== true) {
    throw new Error('设计器未能接受服务端返回的模板内容。');
  }

  const sessionId = crypto.randomUUID().replaceAll('-', '');

  // 保存回执严格闭包绑定本次打开的 boundTemplateId；“另存副本”传 undefined 不改变当前编辑目标。
  await hostBridge.enableSaving(sessionId, async message => {
    const targetId = message.copy ? undefined : boundTemplateId;
    try {
      const saved = await saveDesignTemplateApi(message.content, targetId);
      hostBridge.finishSave(sessionId, message.id, message.copy ? 'copied' : 'saved', null, saved.path);

      if (!isCurrent()) {
        return;
      }

      if (!message.copy) {
        globalThis.localStorage?.setItem(STORAGE_KEY, boundTemplateId);
      }
      onSaved(`模板已持久化保存至服务端：${saved.path}`);
    } catch (error) {
      hostBridge.finishSave(sessionId, message.id, 'cancelled', String(error));
      if (isCurrent()) {
        onError(error);
      }
    }
  });

  return template;
}
