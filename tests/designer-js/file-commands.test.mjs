import assert from "node:assert/strict";
import fs from "node:fs";
import vm from "node:vm";
import test from "node:test";

const project = "src/ArtsReport.Designer.WebAssembly";
const shell = fs.readFileSync(project + "/Components/DesignerShell.razor", "utf8");
const fileTab = shell.split("@if (_activeRibbonTab == RibbonTab.File)")[1].split("@if (_activeRibbonTab == RibbonTab.Report)")[0];

test("文件页只展示四个主要操作和更多文件工具入口", () => {
    assert.ok(fileTab.includes("更多文件工具"), "低频操作没有收进更多文件工具");
    const more = shell.match(/<dialog[^>]*aria-label="更多文件工具"[^>]*>([\s\S]*?)<\/dialog>/);
    assert.ok(more, "更多文件工具缺少独立对话框");
    for (const caption of ["模板源码", "恢复草稿", "下载模板", "FRX 恢复原生留白"]) {
        assert.ok(!fileTab.includes(caption), caption + "直接占用主功能区");
        assert.ok(more[1].includes(caption), caption + "不在更多工具中");
    }
    assert.equal([...fileTab.matchAll(/class="ribbon-large(?: |")/g)].length, 4);
});

test("文件反馈不占标题栏，使用现有画布底部状态栏", () => {
    const title = shell.split('<div class="designer-titlebar">')[1].split('<div class="ribbon-navigation">')[0];
    assert.ok(!title.includes('role="status"'));
    assert.ok(!shell.includes('role="status"'), "辅助对话框不应重复直播底部已有反馈");
    const canvas = fs.readFileSync(project + "/Components/ReportCanvas.razor", "utf8");
    assert.ok(canvas.includes('class="canvas-status"'));
    assert.ok(canvas.includes('class="status-message" role="status"'));
});

test("文件功能区直接提供原生打开、保存与另存为命令", () => {
    assert.ok(/<InputFile\b[^>]*OnChange="OpenLocalFileAsync"/.test(fileTab), "文件页签缺少直接打开模板的原生控件");
    assert.ok(fileTab.includes("SaveFileAsync(false)"), "文件页签缺少保存命令");
    assert.ok(fileTab.includes("SaveFileAsync(true)"), "文件页签缺少另存为命令");
    assert.ok(!shell.includes("打开 / 另存为"));
});

test("草稿和下载有可关闭的对话框，文件操作不在画布中插入面板", () => {
    assert.ok(!shell.includes("_showFilePanel"), "打开或保存会改变画布中的文件面板");
    for (const name of ["恢复草稿", "下载模板"]) {
        const dialog = shell.match(new RegExp('<dialog[^>]*aria-label="' + name + '"[^>]*>([\\s\\S]*?)</dialog>'));
        assert.ok(dialog, name + "缺少独立对话框");
        assert.ok(dialog[1].includes('method="dialog"'), name + "缺少原生关闭操作");
    }
});

test("重复打开同一辅助对话框保留焦点与原生 Escape 行为", () => {
    const window = {};
    vm.runInNewContext(fs.readFileSync(project + "/wwwroot/template-files.js", "utf8"), { window });
    let calls = 0;
    const dialog = { open: false, showModal() { this.open = true; calls++; } };
    window.artsReportFiles.showDialog(dialog);
    window.artsReportFiles.showDialog(dialog);
    assert.equal(calls, 1);
});

for (const blocked of [false, true]) {
    test(blocked ? "下载被浏览器阻止时报告失败并移除临时链接" : "下载副本保留用户选定文件名并移除临时链接", () => {
        const window = {};
        const actions = [];
        const link = {
            click() { actions.push("click"); if (blocked) throw new Error("blocked"); },
            remove() { actions.push("remove"); }
        };
        const document = {
            createElement(name) { assert.equal(name, "a"); return link; },
            body: { appendChild(value) { assert.equal(value, link); actions.push("append"); } }
        };
        vm.runInNewContext(fs.readFileSync(project + "/wwwroot/template-files.js", "utf8"), { window, document });
        const download = () => window.artsReportFiles.download("data:application/octet-stream;base64,AQ==", "月报.xml");
        if (blocked) assert.throws(download, /blocked/);
        else download();
        assert.deepEqual(actions, ["append", "click", "remove"]);
        assert.equal(link.download, "月报.xml");
        assert.equal(link.href, "data:application/octet-stream;base64,AQ==");
    });
}
