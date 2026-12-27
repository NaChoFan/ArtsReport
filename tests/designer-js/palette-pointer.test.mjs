import assert from "node:assert/strict";
import fs from "node:fs";
import test from "node:test";
import vm from "node:vm";

function createClassList() {
    const values = new Set();
    return {
        add: value => values.add(value),
        remove: value => values.delete(value),
        contains: value => values.has(value),
    };
}

test("工具箱窗口级 Pointer 拖动命中最深容器并只提交一次", async () => {
    const listeners = new Map();
    const calls = [];
    const band = {
        dataset: { reportBandId: "Band1", reportWidth: "100", reportHeight: "50" },
        classList: createClassList(),
        closest: selector => selector === "[data-report-band-id]" ? band : null,
        getBoundingClientRect: () => ({ left: 100, top: 200, width: 400, height: 200 }),
    };
    const container = {
        dataset: { reportContainerId: "Card1", reportWidth: "30", reportHeight: "20" },
        classList: createClassList(),
        closest: selector => selector === "[data-report-container-id]" ? container : selector === "[data-report-band-id]" ? band : null,
        getBoundingClientRect: () => ({ left: 180, top: 240, width: 120, height: 80 }),
    };
    const ghost = {
        className: "",
        style: {},
        append() {},
        remove() { this.removed = true; },
    };
    const window = {
        addEventListener: (name, handler) => listeners.set(name, handler),
        removeEventListener: (name, handler) => {
            if (listeners.get(name) === handler) listeners.delete(name);
        },
        setTimeout: handler => handler(),
    };
    const document = {
        elementFromPoint: () => container,
        createElement: tagName => tagName === "div" ? ghost : { textContent: "" },
        body: { appendChild() {} },
    };
    const context = { window, document, Map, Set, Array, Number, Math };
    vm.createContext(context);
    vm.runInContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8"), context);

    const dotnet = {
        invokeMethodAsync: (...arguments_) => {
            calls.push(arguments_);
            return Promise.resolve();
        },
    };
    context.window.artsReportDesigner.startPalettePointerTracking(dotnet, 9, 10, 10, "T", "文本");
    listeners.get("pointermove")({ pointerId: 9, clientX: 240, clientY: 280, preventDefault() {} });
    let prevented = false;
    let stopped = false;
    listeners.get("pointerup")({
        pointerId: 9,
        clientX: 240,
        clientY: 280,
        preventDefault: () => { prevented = true; },
        stopImmediatePropagation: () => { stopped = true; },
    });

    assert.deepEqual(calls, [["CompletePalettePointerDrag", "Band1", "Card1", 15, 10]]);
    assert.equal(prevented, true);
    assert.equal(stopped, true);
    assert.equal(ghost.removed, true);
    assert.equal(container.classList.contains("palette-pointer-target"), false);
});

test("工具箱最后一帧仍在画布内，但实际松手已在画布外时取消放置", () => {
    const listeners = new Map();
    const calls = [];
    const window = {
        addEventListener: (name, handler) => listeners.set(name, handler),
        removeEventListener: (name, handler) => {
            if (listeners.get(name) === handler) listeners.delete(name);
        },
        setTimeout: handler => handler(),
    };
    const ghost = { className: "", style: {}, append() {}, remove() {} };
    const band = {
        dataset: { reportBandId: "Data", reportWidth: "210", reportHeight: "55" },
        classList: createClassList(),
        closest: selector => selector === "[data-report-band-id]" ? band : null,
        getBoundingClientRect: () => ({ left: 0, top: 0, width: 630, height: 165 }),
    };
    const context = {
        window,
        document: {
            elementFromPoint: x => x < 630 ? band : null,
            createElement: tagName => tagName === "div" ? ghost : { textContent: "" },
            body: { appendChild() {} },
        },
        Map,
        Set,
        Array,
        Number,
        Math,
    };
    vm.createContext(context);
    vm.runInContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8"), context);
    const dotnet = { invokeMethodAsync: name => calls.push(name) };

    context.window.artsReportDesigner.startPalettePointerTracking(dotnet, 3, 0, 0, "T", "文本");
    listeners.get("pointermove")({ pointerId: 3, clientX: 20, clientY: 20, preventDefault() {} });
    assert.ok(band.classList.contains("palette-pointer-target"));
    listeners.get("pointerup")({ pointerId: 3, clientX: 635, clientY: 20, preventDefault() {}, stopImmediatePropagation() {} });

    assert.deepEqual(calls, ["CancelTrackedPaletteDrag"]);
    assert.equal(band.classList.contains("palette-pointer-target"), false);
});
