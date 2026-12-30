// 会话凭证留在片段中。请求和资源均相对于当前站点挂载的设计器，禁止跟随重定向。
window.artsReportSessionReady = (async () => {
    const key = location.hash.slice(1);
    if (!/^[a-f0-9]{64}$/.test(key)) return;

    const host = window.artsReportHost;
    const request = (options = {}) => fetch("session", {
        headers: { "X-ArtsReport-Session": key },
        mode: "same-origin", referrerPolicy: "same-origin", redirect: "error", cache: "no-store", ...options
    });
    try {
        const response = await request();
        if (!response.ok) throw new Error();
        const { content, preview, fileName, canSave } = await response.json();
        await host.ready;
        const opened = preview == null ? await host.open(content, fileName)
            : await host.openWithPreviewData(content, fileName, preview);
        if (!opened) throw new Error();

        if (!canSave) return;
        await host.enableSaving(key.slice(0, 32), async message => {
            if (message.type === "artsreport-db") {
                host.finishDatabase(message.session, message.id, null, "设计会话仅使用宿主提供的数据。");
                return;
            }
            if (message.type !== "artsreport-save") return;

            const finish = (status, error) => host.finishSave(message.session, message.id, status, error);
            if (message.copy) {
                finish("cancelled", "该窗口只允许保存当前报表模板。");
                return;
            }
            try {
                const saved = await request({ method: "POST", body: message.content });
                if (!saved.ok || await saved.text() !== "OK") throw new Error();
                finish("saved");
            } catch {
                finish("cancelled", "保存失败，请检查模板内容和设计会话是否有效。");
            }
        });
    } catch (error) {
        const notice = document.createElement("p");
        notice.textContent = "报表设计会话已失效或模板加载失败，请关闭窗口后重新进入。";
        document.body.replaceChildren(notice);
        throw error;
    }
})();
// 未订阅就绪状态的宿主已通过页面提示看到失败原因。
window.artsReportSessionReady.catch(() => {});
