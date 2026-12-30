import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const file = new URL("../../src/ArtsReport.Designer.WebAssembly/wwwroot/designer-preview.js", import.meta.url);
const { attach, detach, printCurrent } = await import("data:text/javascript;base64," + (await readFile(file)).toString("base64"));

function fixture() {
    const el = new EventTarget();
    el.style = {};
    el.closest = () => el;
    el.hasAttribute = name => name === el.mode;
    el.getAttribute = name => name === el.mode ? "currentToken" : null;
    el.URL = "about:srcdoc";
    el.readyState = "complete";
    el.querySelectorAll = () => [el];
    const frame = new EventTarget();
    const calls = [];
    frame.contentDocument = el;
    frame.contentWindow = {
        scrollX: 12, scrollY: 39, scrollTo: (...args) => calls.push(args), print: () => calls.push("print")
    };
    attach(frame, { invokeMethodAsync: async (...args) => calls.push(args) });
    return { frame, calls, el };
}

test("只转交本次预览控件的点击和键盘激活，更新后恢复滚动位置并打印当前帧", async () => {
    const { frame, calls, el } = fixture();
    el.mode = "data-arts-toggle-detail";
    el.dispatchEvent(Object.assign(new Event("keydown"), { key: "Escape" }));
    el.dispatchEvent(Object.assign(new Event("keydown"), { key: "Enter", repeat: true }));
    el.dispatchEvent(new Event("click"));
    el.dispatchEvent(new Event("click"));
    await Promise.resolve();
    assert.deepEqual(calls, [["ActivateAsync", "toggle", "currentToken"]]);
    frame.dispatchEvent(new Event("load"));
    printCurrent(frame);
    assert.deepEqual(calls.slice(1), [[12, 39], "print"]);
    el.mode = "data-arts-table-command";
    el.dispatchEvent(Object.assign(new Event("keydown"), { key: " " }));
    await Promise.resolve();
    el.mode = "data-arts-matrix-detail";
    el.dispatchEvent(Object.assign(new Event("keydown"), { key: "Enter" }));
    await Promise.resolve();
    assert.deepEqual(calls.slice(3), [["ActivateAsync", "table", "currentToken"], ["ActivateAsync", "matrix", "currentToken"]]);
    detach(frame);
    el.dispatchEvent(new Event("click"));
    assert.equal(calls.length, 5);
});

test("导航离开本地预览后不再接受原文档的命令，也不打印其他页面", () => {
    const { frame, calls, el } = fixture();
    el.mode = "data-arts-toggle-detail";
    frame.contentDocument = null;
    el.dispatchEvent(new Event("click"));
    frame.dispatchEvent(new Event("load"));
    printCurrent(frame);
    detach(frame);
    assert.deepEqual(calls, []);
});

test("在当前预览内定位分类书签和首页，失效书签也不能重新加载设计器", () => {
    const { frame, calls, el } = fixture();
    let fragment;
    el.closest = selector => selector.includes("report-hyperlink") ? { getAttribute: () => fragment } : null;
    el.getElementById = id => id === "missing" ? null : { scrollIntoView: () => calls.push(id) };
    fragment = "#bookmark-Dairy Products / 生鲜";
    assert.equal(el.dispatchEvent(new Event("click", { cancelable: true })), false);
    fragment = "#page-1";
    assert.equal(el.dispatchEvent(Object.assign(new Event("keydown", { cancelable: true }), { key: "Enter" })), false);
    fragment = "#missing";
    assert.equal(el.dispatchEvent(new Event("click", { cancelable: true })), false);
    assert.deepEqual(calls, ["bookmark-Dairy Products / 生鲜", "page-1"]);
    detach(frame);
});

test("普通文字和图片的明细点击只转交当前预览登记的短期标识", async () => {
    const { frame, calls, el } = fixture();
    el.mode = "data-ar-detail";
    el.closest = selector => selector.includes("[data-ar-detail]") ? el : null;
    assert.equal(el.dispatchEvent(new Event("click", { cancelable: true })), false);
    await Promise.resolve();
    assert.deepEqual(calls, [["ActivateAsync", "matrix", "currentToken"]]);
    detach(frame);
    el.dispatchEvent(new Event("click"));
    assert.equal(calls.length, 1);
});

test("地图视口以鼠标位置缩放，拖动不触发点击，复位和释放后不留监听器", () => {
    const { frame, el, calls } = fixture();
    const viewport = new EventTarget();
    const layer = { style: {} };
    viewport.querySelector = () => layer;
    viewport.getBoundingClientRect = () => ({ left: 20, top: 30 });
    viewport.setPointerCapture = viewport.setAttribute = viewport.removeAttribute = () => {};
    el.querySelectorAll = selector => selector === ".report-map" ? [viewport] : [];
    frame.dispatchEvent(new Event("load"));
    const gesture = (type, fields) => viewport.dispatchEvent(Object.assign(new Event(type, { cancelable: true }), fields));
    assert.equal(gesture("wheel", { clientX: 120, clientY: 130, deltaY: -120 }), false);
    assert.equal(layer.style.transform, "translate(-20px, -20px) scale(1.2)");
    gesture("pointerdown", { isPrimary: true, pointerId: 1, button: 0, clientX: 120, clientY: 130 });
    gesture("pointermove", { pointerId: 1, buttons: 1, clientX: 150, clientY: 170 });
    gesture("pointerup", { pointerId: 1 });
    assert.equal(layer.style.transform, "translate(10px, 20px) scale(1.2)");
    assert.equal(gesture("click", { detail: 1 }), false);
    gesture("keydown", { key: "Home" });
    assert.equal(layer.style.transform, "");
    detach(frame);
    assert.equal(gesture("wheel", { clientX: 120, clientY: 130, deltaY: -120 }), true);
    assert.equal(layer.style.transform, "");
    assert.deepEqual(calls, []);
});
