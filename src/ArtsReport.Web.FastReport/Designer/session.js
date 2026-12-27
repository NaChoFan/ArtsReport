// 仅在旧宿主嵌入入口启用，独立设计器仍使用原来的文件命令。
(async () => {
    const key = location.hash.slice(1);
    if (!/^[a-f0-9]{64}$/.test(key)) return;
    const host = window.artsReportHost;
    const headers = { 'X-ArtsReport-Session': key };
    const request = options => fetch('session', { headers, cache: 'no-store', ...options });
    const fail = message => {
        const notice = document.createElement('p');
        notice.textContent = message;
        document.body.replaceChildren(notice);
    };
    try {
        const response = await request();
        const {content, preview} = await response.json();
        if (!response.ok || typeof content !== 'string') throw new Error();
        await host.ready;
        if (!await host.openWithPreviewData(content, 'report.artsreport.json', preview)) throw new Error();
        await host.enableSaving(key.slice(0, 32), async message => {
            const finish = (status, error) => host.finishSave(message.session, message.id, status, error);
            if (message.copy) {
                finish('cancelled', '当前窗口仅允许保存当前模板，请在业务系统中新建副本。');
                return;
            }
            try {
                const save = await request({method: 'POST', body: message.content});
                if (!save.ok || await save.text() !== 'OK') throw new Error();
                finish('saved');
            } catch {
                finish('cancelled', '模板保存失败，请核对会话有效期及服务端保存结果。');
            }
        });
    } catch {
        fail('报表设计会话已失效或模板加载失败，请关闭窗口后重新进入。');
    }
})();
