import assert from "node:assert/strict";
import fs from "node:fs";
import test from "node:test";
import vm from "node:vm";

const designerJs = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8");
const scriptEditorJs = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/script-editor.js", "utf8");
const cmBundleJs = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/lib/codemirror-csharp.bundle.js", "utf8");
const indexHtml = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/index.html", "utf8");

test("wireScriptEditor 同步行号滚动并支持 Tab 插入四个空格", () => {
    const context = vm.createContext({ window: {}, Event: class { constructor(type, init) { this.type = type; this.bubbles = init?.bubbles; } } });
    vm.runInContext(designerJs, context);

    const listeners = {};
    let dispatched = null;
    const editor = {
        dataset: {},
        value: "line1\nline2",
        selectionStart: 6,
        selectionEnd: 6,
        scrollTop: 0,
        addEventListener(type, fn) { listeners[type] = fn; },
        dispatchEvent(ev) { dispatched = ev; },
    };
    const gutter = { scrollTop: 0 };

    context.window.artsReportDesigner.wireScriptEditor(editor, gutter);
    editor.scrollTop = 120;
    listeners.scroll();
    assert.equal(gutter.scrollTop, 120);

    let prevented = false;
    listeners.keydown({ key: "Tab", preventDefault() { prevented = true; } });
    assert.equal(prevented, true);
    assert.equal(editor.value, "line1\n    line2");
    assert.equal(editor.selectionStart, 10);
    assert.equal(editor.selectionEnd, 10);
    assert.equal(dispatched?.type, "input");
});

test("focusScriptRange 选中目标字符区间并同步滚到目标行", () => {
    const context = vm.createContext({ window: {}, getComputedStyle: () => ({ lineHeight: "20px" }) });
    vm.runInContext(designerJs, context);

    let focused = false;
    let range = null;
    const editor = {
        value: "0123456789abcdefghij",
        scrollTop: 0,
        focus() { focused = true; },
        setSelectionRange(start, end) { range = [start, end]; },
    };
    const gutter = { scrollTop: 0 };

    context.window.artsReportDesigner.focusScriptRange(editor, gutter, 5, 6, 10);
    assert.equal(focused, true);
    assert.deepEqual(range, [5, 11]);
    assert.equal(editor.scrollTop, 140);
    assert.equal(gutter.scrollTop, 140);
});

test("离线 CodeMirror 6 资源包与 index.html 构建版本保持一致且导出完整 API", () => {
    const build = indexHtml.match(/name="artsreport-designer-build" content="([^"]+)"/)?.[1];
    assert.ok(build);
    assert.ok(indexHtml.includes(`lib/codemirror-csharp.bundle.js?v=${build}`));
    assert.ok(indexHtml.includes(`script-editor.js?v=${build}`));

    const sandbox = {
        window: {},
        self: {},
        document: {
            documentElement: { style: {} },
            createElement: () => ({ style: {} })
        },
        navigator: { userAgent: "node" },
        console,
        setTimeout,
        clearTimeout
    };
    sandbox.window = sandbox;
    sandbox.self = sandbox;
    sandbox.globalThis = sandbox;
    vm.runInContext(cmBundleJs, vm.createContext(sandbox));

    const cm = sandbox.ArtsReportCodeMirror;
    assert.ok(cm);
    assert.equal(typeof cm.EditorView, "function");
    assert.equal(typeof cm.EditorState?.create, "function");
    assert.equal(typeof cm.autocompletion, "function");
    assert.equal(typeof cm.hoverTooltip, "function");
    assert.equal(typeof cm.setDiagnostics, "function");
    assert.ok(cm.csharpLanguage);
    assert.ok(cm.csharpHighlightStyle);
});

test("artsReportScriptEditor 支持 CodeMirror 挂载、补全回调、诊断与安全降级", async () => {
    let capturedCompletionSource = null;
    let capturedUpdateListener = null;
    let startCompletionCalls = 0;
    let lastDispatched = null;

    class FakeEditorView {
        constructor({ state, parent }) {
            this.parent = parent;
            this.focused = false;
            this.destroyed = false;
            this.state = {
                doc: {
                    _text: state.doc,
                    get length() { return this._text.length; },
                    toString() { return this._text; }
                },
                sliceDoc(from, to) { return this.doc._text.slice(from, to); }
            };
        }
        focus() { this.focused = true; }
        dispatch(tr) {
            lastDispatched = tr;
            if (tr?.changes) {
                const { from, to, insert } = tr.changes;
                const cur = this.state.doc._text;
                this.state.doc._text = cur.slice(0, from) + insert + cur.slice(to);
            }
        }
        destroy() { this.destroyed = true; }
    }
    FakeEditorView.theme = () => ({});
    FakeEditorView.updateListener = { of: fn => { capturedUpdateListener = fn; return {}; } };
    FakeEditorView.domEventHandlers = () => ({});
    FakeEditorView.scrollIntoView = (pos, opts) => ({ scrollIntoView: { pos, opts } });

    const context = vm.createContext({
        window: {},
        document: {
            createElement: () => ({ className: "", textContent: "", children: [], appendChild(c) { this.children.push(c); } })
        },
        setTimeout: fn => { fn(); return 1; },
        clearTimeout: () => {}
    });
    context.window.ArtsReportCodeMirror = {
        EditorState: { create: cfg => cfg },
        EditorView: FakeEditorView,
        keymap: { of: () => ({}) },
        lineNumbers: () => ({}),
        highlightActiveLine: () => ({}),
        highlightActiveLineGutter: () => ({}),
        history: () => ({}),
        foldGutter: () => ({}),
        drawSelection: () => ({}),
        indentOnInput: () => ({}),
        indentUnit: { of: () => ({}) },
        bracketMatching: () => ({}),
        closeBrackets: () => ({}),
        highlightSelectionMatches: () => ({}),
        lintGutter: () => ({}),
        csharpLanguage: {},
        csharpHighlightStyle: {},
        syntaxHighlighting: () => ({}),
        autocompletion: cfg => { capturedCompletionSource = cfg.override[0]; return {}; },
        hoverTooltip: () => ({}),
        closeBracketsKeymap: [],
        completionKeymap: [],
        defaultKeymap: [],
        searchKeymap: [],
        historyKeymap: [],
        foldKeymap: [],
        indentWithTab: {},
        startCompletion: () => { startCompletionCalls++; return true; },
        setDiagnostics: (_state, diags) => ({ diagnostics: diags }),
        placeholder: () => ({})
    };

    vm.runInContext(scriptEditorJs, context);
    const api = context.window.artsReportScriptEditor;
    const container = { innerHTML: "old" };
    const invoked = [];
    const dotNetRef = {
        async invokeMethodAsync(method, ...args) {
            invoked.push([method, ...args]);
            if (method === "RequestCompletionsAsync") {
                return {
                    replaceStart: 7,
                    replaceEnd: 7,
                    items: [{
                        label: "GetColumnValue",
                        insertText: 'GetColumnValue("")',
                        kind: "method",
                        detail: "object? GetColumnValue(string)",
                        documentation: "读取字段",
                        cursorOffsetDelta: -2,
                        triggerNextCompletion: true
                    }]
                };
            }
            return null;
        }
    };

    const mounted = api.mount(container, dotNetRef, "Report.", "placeholder", [
        { code: "CS1002", message: "应输入 ;", startOffset: 6, endOffset: 7 }
    ]);
    assert.equal(mounted.mode, "codemirror");
    assert.equal(lastDispatched.diagnostics.length, 1);
    assert.equal(lastDispatched.diagnostics[0].source, "CS1002");

    // 触发补全并应用（光标应自动回退进双引号，且自动触发下一轮字段补全）
    const completion = await capturedCompletionSource({
        pos: 7,
        explicit: false,
        state: { doc: { length: 7, toString: () => "Report." }, sliceDoc: (a, b) => "Report.".slice(a, b) }
    });
    assert.equal(completion.options.length, 1);
    const mockView = new FakeEditorView({ state: { doc: "Report." }, parent: container });
    completion.options[0].apply(mockView, completion.options[0], 7, 7);
    assert.equal(mockView.state.doc.toString(), 'Report.GetColumnValue("")');
    assert.equal(lastDispatched.selection.anchor, 'Report.GetColumnValue("'.length);
    assert.equal(startCompletionCalls, 1);

    // 外部写入与选区聚焦
    assert.equal(api.setValue(container, "Report.GetColumnValue(\"基本信息.性别\");"), true);
    assert.equal(api.focusRange(container, 7, 14), true);
    assert.equal(lastDispatched.selection.anchor, 7);
    assert.equal(lastDispatched.selection.head, 21);

    // 文档变更同步回 .NET
    capturedUpdateListener({ docChanged: true });
    assert.ok(invoked.some(([method]) => method === "OnEditorContentChangedAsync"));

    api.dispose(container);

    // 无 CodeMirror 时安全降级
    context.window.ArtsReportCodeMirror = null;
    assert.equal(api.mount(container, dotNetRef, "", "", []).mode, "fallback");
});
