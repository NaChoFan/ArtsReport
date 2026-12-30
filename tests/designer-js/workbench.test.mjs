import assert from "node:assert/strict";
import fs from "node:fs";
import vm from "node:vm";
import test from "node:test";

const project = "src/ArtsReport.Designer.WebAssembly/";
const source = fs.readFileSync(project + "wwwroot/designer.js", "utf8");
const shell = fs.readFileSync(project + "Components/DesignerShell.razor", "utf8");

test("模板问题定位只滚动本设计器的实际选区，优先单元格并把键盘交还画布", () => {
    const window = {}, calls = [];
    vm.runInNewContext(source, { window });
    const reveal = window.artsReportDesigner.revealValidationSelection;
    let selection;
    const canvas = {
        querySelector(selector) {
            if (!selection.includes(selector)) return null;
            return { scrollIntoView: options => calls.push([selector, options.block, options.inline]) };
        },
        focus: options => calls.push(["focus", options.preventScroll])
    };
    const panel = { closest: selector => selector === ".designer-root"
        ? { querySelector: name => name === ".canvas-host" ? canvas : null } : null };
    const order = [".primary-selected .selected-table-cell", ".primary-selected", ".band-surface.selected", ".page-surface"];
    for (let index = 0; index < order.length; index++) {
        selection = order.slice(index);
        reveal(panel);
        assert.deepEqual(calls.splice(0), [[order[index], "nearest", "nearest"], ["focus", true]]);
    }
    selection = [];
    reveal(panel);
    reveal(null);
    assert.deepEqual(calls, []);
});

test("功能区撤销与插入取消各执行一次，输入框、输入法和画布按键留给原处理方", () => {
    const listeners = {}, clicks = [];
    let preview = false;
    const root = {
        dataset: {},
        querySelector(selector) {
            const command = selector.match(/data-designer-command="(.+?)"/)?.[1];
            if (command === "back" && !preview) return null;
            return { click: () => clicks.push(command) };
        },
    };
    const document = {
        addEventListener(name, handler) { listeners[name] = handler; },
        querySelector: selector => selector === ".designer-root" ? root : null,
    };
    vm.runInNewContext(source, { window: {}, document });
    function press(key, inside, modifiers = {}) {
        const result = [];
        listeners.keydown({ key, ...modifiers,
            target: { closest: selector => selector === ".designer-root" || selector.split(",").map(s => s.trim()).includes(inside) },
            preventDefault: () => result.push("prevent"), stopPropagation: () => result.push("stop") });
        return result;
    }
    for (const inside of [".canvas-host", "input", "textarea", "select", "[contenteditable]"]) {
        assert.deepEqual(press("z", inside, {ctrlKey:true}), []);
    }
    assert.deepEqual(press("Enter", "input", {isComposing:true}), ["stop"]);
    assert.deepEqual(press("z", "button", {ctrlKey:true}), ["prevent"]);
    press("Z", "button", {ctrlKey:true, shiftKey:true});
    press("Escape", "button");
    preview = true;
    assert.deepEqual(press("Escape", ".canvas-host"), ["prevent", "stop"]);
    assert.deepEqual(clicks, ["undo", "redo", "cancel-insert", "back"]);
});

test("设计器捕获文件与预览快捷键，尊重弹窗、忙碌状态和输入法", () => {
    const clicks = [];
    let listener, modal = false;
    const root = { inert: false, dataset: { busy: "false" },
        querySelector(selector) {
            const command = selector.match(/data-designer-command="(.+?)"/)?.[1];
            if (command && shell.includes(selector.slice(1,-1))) return { click: () => clicks.push(command) };
        } };
    const document = {
        querySelector: selector => selector.includes("dialog") ? modal : root,
        addEventListener(name, handler, capture) { if (name === "keydown" && capture) listener = handler; }
    };
    vm.runInNewContext(source, { window: {}, document });
    assert.equal(typeof listener, "function");
    function key(key, options = {}) {
        let prevented = false;
        listener({key, preventDefault() { prevented = true; }, ...options});
        return prevented;
    }
    const target = {matches: () => true, blur: () => clicks.push("commit")};
    assert.ok(key("s",{ctrlKey:true,target}));
    assert.ok(key("S",{ctrlKey:true,shiftKey:true}));
    assert.ok(key("o",{ctrlKey:true}));
    assert.ok(key("F5"));
    assert.ok(key("Escape"));
    for (const options of [{}, {ctrlKey:true, isComposing:true}, {ctrlKey:true,altKey:true}, {ctrlKey:true,defaultPrevented:true}])
        assert.equal(key("s",options),false);
    assert.equal(key("z",{ctrlKey:true}),false);
    modal = true;
    assert.equal(key("Escape"),false);
    assert.equal(key("F5"),true);
    modal = false;
    root.dataset.busy = "true";
    key("o",{ctrlKey:true});
    assert.deepEqual(clicks,["commit","save","save-as","open","preview","back"]);
});

test("插入和属性面板提供原先只能从组件栏或模板源码使用的能力", () => {
    const inspector = fs.readFileSync(project + "Components/PropertyInspector.razor", "utf8");
    for (const action of ["State.AddCellularText","State.AddZipCode"])
        assert.ok(shell.includes(action), action);
    for (const name of ["超链接","书签","水印","镜像页边距","双遍","OutlineExpression"])
        assert.ok(inspector.includes(name), name);
});

test("设计器移除预览页签和业务输出，保留模板下载、校验和预览，移除手动数据设置", () => {
    assert.doesNotMatch(shell, /RibbonTab\.Preview|_xlsx|SheetFreeze|Export\w+Async|ContinuationDialog|断打|导出文档|导出表格|导出图片|图形与打印文件|<a\s+[^>]*download=/);
    assert.match(shell, /下载模板副本/);
    const quick = shell.slice(shell.indexOf('class="quick-access"'), shell.indexOf('id="ribbon-actions"'));
    for (const name of ["validate", "preview"]) assert.ok(quick.includes(`data-designer-command="${name}"`));
    assert.doesNotMatch(shell, /preview-data|PreviewDataEditor|OpenPreviewDataAsync|预览数据设置/);
    assert.match(shell, /<DesignerPreviewFrame\s+@ref="_previewFrame"\s+Html="@State\.PreviewHtml"/);
    const preview = fs.readFileSync(project + "Components/DesignerPreviewFrame.razor", "utf8");
    assert.match(preview, /\[Parameter\]\s+public string\? Html\b/);
    assert.match(preview, /<iframe\b[^>]*srcdoc="@Html"/);
});

test("水印只接受可解码且尺寸受限的静态 PNG，解码后释放位图", async () => {
    const png = Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=", "base64");
    let released = 0;
    const window = {};
    vm.runInNewContext(source, {window, Blob, createImageBitmap: async () => ({width:1,height:1,close(){released++;}})});
    const check = window.artsReportDesigner.validateWatermarkPng;
    assert.equal(await check(png),true);
    assert.equal(await check(png.subarray(0,40)),false);
    assert.equal(await check(Buffer.from("<svg/>")),false);
    const huge = Buffer.from(png);
    huge.writeUInt32BE(99999,16);
    assert.equal(await check(huge),false);
    const animation = Buffer.from(png);
    animation.write("acTL",37);
    assert.equal(await check(animation),false);
    assert.equal(released,1);
    assert.equal(await check(png),true);
    assert.equal(released,2);
});

test("图片水印与明细跳转配置可在属性中编辑", () => {
    const inspector = fs.readFileSync(project + "Components/PropertyInspector.razor", "utf8");
    for (const name of ["LoadWatermarkImageAsync","ImageTransparency","ShowImageOnTop","DetailParameterName","DetailTarget"])
        assert.ok(inspector.includes(name),name);
});
