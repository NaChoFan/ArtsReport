// 文件句柄仅保存在当前页面内存中；模板不能指定磁盘路径或自行取得写权限。
window.artsReportFiles = (() => {
    const handles = new Map();
    let nextId = 0;
    let dirty = false;
    const draftKey = "ArtsReport.Recovery.v1";
    const maximumDraftLength = 2 * 1024 * 1024;
    const warnBeforeUnload = event => {
        event.preventDefault();
        event.returnValue = true;
    };
    return {
        closeWizard(dialog) {
            if (dialog.open) dialog.close();
        },
        showDialog(dialog, waitForClose = false) {
            if (dialog.open) return;
            dialog.showModal();
            // 原生关闭、Esc 与辅助技术的关闭手势都由同一个 close 事件触发草稿清理。
            if (waitForClose) return new Promise(resolve => dialog.addEventListener("close", () => resolve(), { once: true }));
        },
        download(url, fileName) {
            const link = document.createElement("a");
            link.href = url;
            link.download = fileName;
            document.body.appendChild(link);
            try { link.click(); } finally { link.remove(); }
        },
        setDirty(value) {
            // 仅有未保存修改时挂载提示；该事件不能承担异步写盘，也不保证操作系统强退时触发。
            if (dirty === value) return;
            dirty = value;
            if (dirty) window.addEventListener("beforeunload", warnBeforeUnload);
            else window.removeEventListener("beforeunload", warnBeforeUnload);
        },
        saveDraft(content, fileName) {
            if (typeof content !== "string" || content.length > maximumDraftLength)
                throw new Error("恢复草稿超过 200 万字符，请保存为模板文件。");
            // 默认不写入任何模板。仅显式点击时保存到当前页签会话，避免跨用户/跨页签串写。
            window.sessionStorage.setItem(draftKey, JSON.stringify({ version: 1, content, fileName, savedAt: new Date().toISOString() }));
        },
        loadDraft() {
            const raw = window.sessionStorage.getItem(draftKey);
            if (!raw) return null;
            const draft = JSON.parse(raw);
            if (!draft || draft.version !== 1 || typeof draft.content !== "string" || draft.content.length > maximumDraftLength || typeof draft.fileName !== "string")
                throw new Error("恢复草稿无效或版本不支持，原报表未改变。");
            return draft;
        },
        clearDraft() { window.sessionStorage.removeItem(draftKey); },
        async choose(suggestedName) {
            if (typeof window.showSaveFilePicker !== "function") return { status: "unsupported" };
            try {
                // 必须在用户点击后立即调用，不能先等待序列化或动态加载模块，否则会丢失用户激活。
                const handle = await window.showSaveFilePicker({
                    suggestedName, excludeAcceptAllOption: true,
                    types: [{ description: "报表模板", accept: { "application/octet-stream": [".json", ".xml", ".frx"] } }]
                });
                if (!/\.(json|xml|frx)$/i.test(handle.name)) throw new Error("文件名必须以 .json、.xml 或 .frx 结尾。");
                const id = String(++nextId);
                handles.set(id, handle);
                return { status: "selected", id, name: handle.name };
            } catch (error) {
                if (error.name === "AbortError") return { status: "cancelled" };
                throw error;
            }
        },
        async write(id, content) {
            const handle = handles.get(id);
            if (!handle) throw new Error("保存目标已失效，请重新另存为。");
            const stream = await handle.createWritable();
            try {
                await stream.write(content);
                // close 完成才算真正提交，不能在 write 后提前通知 .NET 清除未保存标记。
                await stream.close();
            } catch (error) {
                try { await stream.abort(); } catch { /* 保留原始写入错误。 */ }
                throw error;
            }
        },
        release(id) { handles.delete(id); }
    };
})();
