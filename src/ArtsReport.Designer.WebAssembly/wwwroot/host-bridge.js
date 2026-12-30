// 仅供同源嵌入宿主调用。承载状态和格式规则的唯一入口仍在 DesignerState。
(() => {
    let instance;
    let complete;
    const ready = new Promise(resolve => { complete = resolve; });
    let saveSession;
    let saveTransport;
    let savedPath;
    // 令牌只在当前页面内使用，绝不进入模板、服务地址、浏览器存储或宿主消息。
    let libraryToken = '';
    const serverHeaders = () => libraryToken ? { Authorization: 'Bearer ' + libraryToken } : {};
    const libraryUrl = '/api/templates';
    function templateUrl(code) {
        if (typeof code !== 'string' || !/^[a-z0-9_-]{1,64}$/i.test(code) || code.toLowerCase() === 'capabilities')
            throw new Error('模板编码只能使用 1–64 个字母、数字、下划线或短横线，且不能使用保留名称 capabilities。');
        return libraryUrl + '/' + code;
    }
    async function send(url, method = 'GET', payload) {
        if (saveSession) throw new Error('当前保存操作由宿主管理。');
        const headers = { ...serverHeaders(), Accept: 'application/json' };
        if (payload) headers['Content-Type'] = 'application/json';
        let response;
        try {
            response = await fetch(url, {
                method, headers, body: JSON.stringify(payload), signal: AbortSignal.timeout(30000),
                mode: 'same-origin', redirect: 'error', cache: 'no-store'
            });
        } catch {
            throw new Error('无法连接模板库，请检查网络并刷新列表后确认版本。');
        }
        if (response.status === 401 || response.status === 403) {
            libraryToken = '';
            throw new Error('请检查访问令牌和模板权限。');
        }
        if (response.status === 204) return null;
        const data = await response.json().catch(() => null);
        if (!response.ok) throw new Error(data?.message || '模板库请求失败（HTTP ' + response.status + '）。');
        if (!data) throw new Error('模板库返回了无法读取的数据。');
        return data;
    }
    window.artsReportLibrary = {
        async discover() {
            const args = new URLSearchParams(window.location.search);
            const code = args.get('templateCode') || '';
            const open = args.get('templates') === '1' || !!code;
            // 嵌入式宿主维持原保存约定，仅在明确请求模板库时允许 iframe 接入。
            if (window.chrome?.webview || saveSession || (!open && window.top !== window.self)) return null;
            try {
                const info = await send(libraryUrl + '/capabilities');
                if (info.enabled === true && !saveSession) return { requiresToken: !!info.requiresToken, open, code };
            } catch { /* 独立 WASM 和静态托管无模板服务，沿用本地文件流程。 */ }
            return null;
        },
        signOut() { libraryToken = ''; },
        needsToken() { return !libraryToken; },
        async list(token) {
            if (token != null) libraryToken = token.trim();
            try {
                const rows = await send(libraryUrl);
                if (!Array.isArray(rows)) throw new Error('模板列表返回格式无效。');
                return rows;
            } catch (error) {
                if (token != null) libraryToken = '';
                throw error;
            }
        },
        get(code, version) {
            if (!Number.isInteger(version) || version < 0) throw new Error('模板版本无效。');
            return send(templateUrl(code) + (version > 0 ? '/versions/' + version : ''));
        },
        history(code) { return send(templateUrl(code) + '/versions'); },
        save(code, name, category, content, fileName, expectedVersion) {
            return send(templateUrl(code), 'PUT', { name, category, content, fileName, expectedVersion });
        },
        publish(code, expectedVersion) {
            return send(templateUrl(code) + '/publish', 'POST', { expectedVersion });
        },
        remove(code, version) {
            return send(templateUrl(code) + '?expectedVersion=' + version, 'DELETE');
        }
    };
    const pendingSaves = new Map();
    const pendingDbCalls = new Map();
    window.artsReportHost = {
        ready,
        attach(reference) { instance = reference; complete(); },
        detach() {
            libraryToken = '';
            instance = undefined;
            saveSession = undefined;
            saveTransport = undefined;
            savedPath = undefined;
            for (const pending of pendingSaves.values()) { clearTimeout(pending.timer); pending.reject(new Error('设计器已关闭')); }
            pendingSaves.clear();
            for (const pending of pendingDbCalls.values()) { clearTimeout(pending.timer); pending.reject(new Error('设计器已关闭')); }
            pendingDbCalls.clear();
        },
        // 仅由固定同源原生宿主显式启用；旧宿主和独立浏览器保留原文件保存行为。
        async enableSaving(session, transport) {
            await ready;
            if (!instance || typeof transport !== 'function' || !/^[a-f0-9]{32}$/.test(session)) throw new Error('产品保存通道不可用');
            savedPath = undefined;
            saveSession = session;
            saveTransport = transport;
            await instance.invokeMethodAsync('ConfigureHostSavingAsync', true);
        },
        async enableWebViewSaving(session) {
            if (!window.chrome?.webview) throw new Error('产品WebView保存通道不可用');
            return window.artsReportHost.enableSaving(session, message => window.chrome.webview.postMessage(message));
        },
        save(content, copy) {
            if (!instance || !saveSession) return Promise.reject(new Error('产品保存通道未配置'));
            if (typeof content !== 'string') return Promise.reject(new Error('保存正文必须为字符串'));
            // 内网 HTTP 可能没有 randomUUID，仍使用浏览器提供的随机字节区分并发保存。
            const id = typeof crypto.randomUUID === 'function' ? crypto.randomUUID().replaceAll('-', '') :
                Array.from(crypto.getRandomValues(new Uint8Array(16)), b => b.toString(16).padStart(2, '0')).join('');
            const request = { type: 'artsreport-save', session: saveSession, id, copy: !!copy, content };
            if (JSON.stringify(request).length > 16 * 1024 * 1024) return Promise.reject(new Error('保存消息超过16Mi字符限制'));
            return new Promise((resolve, reject) => {
                const timer = setTimeout(() => { pendingSaves.delete(id); reject(new Error('等待产品保存超时；请检查当前报表后再重试')); }, 120000);
                pendingSaves.set(id, { resolve, reject, timer });
                try { saveTransport(request); }
                catch (error) { clearTimeout(timer); pendingSaves.delete(id); reject(error); }
            });
        },
        getSavedPath() { return savedPath || null; },
        finishSave(session, id, status, error, path) {
            if (session !== saveSession) return;
            const pending = pendingSaves.get(id);
            if (!pending) return;
            clearTimeout(pending.timer); pendingSaves.delete(id);
            if (error) pending.reject(new Error(error));
            else if (['saved', 'copied', 'cancelled'].includes(status)) { savedPath = typeof path === 'string' ? path : null; pending.resolve(status); }
            else pending.reject(new Error('产品返回未知保存状态'));
        },
        async requestSave() {
            await ready;
            if (!instance || !saveSession) throw new Error('产品保存通道未配置');
            return instance.invokeMethodAsync('SaveHostTemplateAsync');
        },
        // 仅当前旧宿主窗口的显示策略。模板正文和临时数据不携带此配置。
        async configureLegacyPreview(page, pageOf) {
            await ready;
            if (!instance) throw new Error('设计器已关闭');
            if (typeof page !== 'string' || typeof pageOf !== 'string') throw new Error('页码资源无效');
            return instance.invokeMethodAsync('ConfigureLegacyPreview', page, pageOf);
        },
        async open(content, fileName) {
            await ready;
            if (!instance) throw new Error('设计器已关闭');
            return instance.invokeMethodAsync('OpenHostTemplateAsync', content, fileName);
        },
        async openWithPreviewData(content, fileName, previewData) {
            await ready;
            if (!instance) throw new Error('设计器已关闭');
            if (typeof previewData !== 'string' || previewData.length > 1024 * 1024) throw new Error('预览会话数据无效或过大');
            return instance.invokeMethodAsync('OpenHostTemplateWithPreviewDataAsync', content, fileName, previewData);
        },
        // 只接受宿主显式JSON，不从模板Source取数；正文大小/架构由.NET唯一入口再次校验。
        async getPreviewDataScope() {
            await ready;
            if (!instance) throw new Error('设计器已关闭');
            return instance.invokeMethodAsync('GetHostPreviewDataScope');
        },
        async setPreviewData(content, scope) {
            await ready;
            if (!instance) throw new Error('设计器已关闭');
            if (typeof content !== 'string' || content.length > 1024 * 1024) throw new Error('预览会话数据无效或过大');
            if (!/^[a-f0-9]{32}$/.test(scope)) throw new Error('预览文档会话无效');
            return instance.invokeMethodAsync('SetHostPreviewDataAsync', scope, content);
        },
        async revokePreviewData(scope) {
            await ready;
            if (!instance) return;
            if (!/^[a-f0-9]{32}$/.test(scope)) throw new Error('预览文档会话无效');
            return instance.invokeMethodAsync('RevokeHostPreviewData', scope);
        },
        async export(fileName) {
            await ready;
            if (!instance) throw new Error('设计器已关闭');
            return instance.invokeMethodAsync('ExportHostTemplateAsync', fileName);
        },
        async hasChanges() {
            await ready;
            if (!instance) return false;
            return instance.invokeMethodAsync('HasHostChanges');
        },
        // 统一数据库代理通道：桌面 WebView 宿主走消息桥，Web 端自动请求同源 Server API。
        async invokeDatabase(action, payloadJson) {
            if (!['providers', 'test', 'tables', 'columns', 'preview'].includes(action)) {
                throw new Error('不支持的数据库操作：' + action);
            }
            const body = typeof payloadJson === 'string' ? payloadJson : JSON.stringify(payloadJson || {});
            if (saveSession && typeof saveTransport === 'function') {
                const id = typeof crypto.randomUUID === 'function' ? crypto.randomUUID().replaceAll('-', '') :
                    Array.from(crypto.getRandomValues(new Uint8Array(16)), b => b.toString(16).padStart(2, '0')).join('');
                const request = { type: 'artsreport-db', session: saveSession, id, action, payload: body };
                if (JSON.stringify(request).length > 16 * 1024 * 1024) throw new Error('数据库请求消息超过限制');
                return new Promise((resolve, reject) => {
                    const timer = setTimeout(() => { pendingDbCalls.delete(id); reject(new Error('等待桌面宿主数据库操作超时，请检查数据库网络或超时配置')); }, 60000);
                    pendingDbCalls.set(id, { resolve, reject, timer });
                    try { saveTransport(request); }
                    catch (error) { clearTimeout(timer); pendingDbCalls.delete(id); reject(error); }
                });
            }
            let response;
            try {
                response = await fetch('/api/designer/database/' + action, {
                    method: 'POST',
                    mode: 'same-origin', redirect: 'error',
                    headers: { ...serverHeaders(), 'Content-Type': 'application/json' },
                    body
                });
            } catch (error) {
                throw new Error('无法连接后端数据连接代理服务（' + (error?.message || '网络不可达') + '）。请通过 ArtsReport Server 或桌面端宿主打开设计器。');
            }
            const text = await response.text();
            if (!response.ok) {
                if (response.status === 404 || response.status === 405) {
                    throw new Error('当前运行环境未启用数据连接代理接口（需要通过 ArtsReport Server 或桌面宿主运行设计器）。');
                }
                throw new Error('数据库代理服务返回 HTTP ' + response.status + '：' + (text || '请检查服务端日志'));
            }
            return text;
        },
        finishDatabase(session, id, responseJson, error) {
            if (session !== saveSession) return;
            const pending = pendingDbCalls.get(id);
            if (!pending) return;
            clearTimeout(pending.timer);
            pendingDbCalls.delete(id);
            if (error) pending.reject(new Error(error));
            else pending.resolve(typeof responseJson === 'string' ? responseJson : JSON.stringify({ success: false, error: '宿主未返回有效结果' }));
        }
    };
})();
