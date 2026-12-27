import assert from "node:assert/strict";
import fs from "node:fs";
import test from "node:test";
import vm from "node:vm";

function createHarness() {
    const listeners = new Map();
    const frames = [];
    const window = {
        addEventListener(name, handler) {
            const handlers = listeners.get(name) || [];
            handlers.push(handler);
            listeners.set(name, handlers);
        },
        removeEventListener(name, handler) {
            listeners.set(name, (listeners.get(name) || []).filter(item => item !== handler));
        },
        requestAnimationFrame(handler) {
            frames.push(handler);
            return frames.length;
        },
        cancelAnimationFrame() {},
    };
    const context = { window, document: {}, Map, Set, Array, Number, Math, Promise };
    vm.createContext(context);
    vm.runInContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8"), context);
    const dispatch = (name, event) => {
        for (const handler of [...(listeners.get(name) || [])]) handler(event);
    };
    return { context, dispatch, frames };
}

test("轻点原生元素保留单击与双击，达到三像素后才由画布捕获一次", () => {
    const { context, dispatch } = createHarness();
    const captured = [];
    const element = { setPointerCapture: id => captured.push(id), hasPointerCapture: () => false };
    const pointer = (x, y) => ({ pointerId: 5, clientX: x, clientY: y, preventDefault() {} });
    dispatch("pointerdown", pointer(20, 10));
    dispatch("pointermove", pointer(21, 10));
    context.window.artsReportDesigner.startPointerTracking(element, {}, 5);
    dispatch("pointermove", pointer(22, 11));
    assert.deepEqual(captured, []);
    dispatch("pointermove", pointer(23, 10));
    dispatch("pointermove", pointer(24, 12));
    assert.deepEqual(captured, [5]);
});

test("快速拖动在异步跟踪建立前结束时仍补交 move 和 up", async () => {
    const { context, dispatch } = createHarness();
    const calls = [];
    const element = {
        setPointerCapture() {},
        hasPointerCapture: () => false,
    };
    const dotnet = {
        invokeMethodAsync(...arguments_) {
            calls.push(arguments_);
            return Promise.resolve();
        },
    };

    dispatch("pointerdown", { pointerId: 7, clientX: 100, clientY: 80 });
    dispatch("pointermove", { pointerId: 7, clientX: 148, clientY: 96 });
    dispatch("pointerup", { pointerId: 7, clientX: 148, clientY: 96 });
    context.window.artsReportDesigner.startPointerTracking(element, dotnet, 7);
    await Promise.resolve();
    await Promise.resolve();
    await new Promise(resolve => setImmediate(resolve));

    assert.deepEqual(JSON.parse(JSON.stringify(calls)), [
        ["ContinueTrackedPointer", 148, 96, 7],
        ["EndTrackedPointer"],
    ]);
});

test("正常按下后建立跟踪时通过动画帧补交当前坐标", async () => {
    const { context, dispatch, frames } = createHarness();
    const calls = [];
    const element = { setPointerCapture() {}, hasPointerCapture: () => false };
    const dotnet = { invokeMethodAsync: (...arguments_) => { calls.push(arguments_); return Promise.resolve(); } };

    dispatch("pointerdown", { pointerId: 8, clientX: 40, clientY: 50 });
    context.window.artsReportDesigner.startPointerTracking(element, dotnet, 8);
    assert.equal(frames.length, 1);
    frames.shift()();
    await Promise.resolve();
    await Promise.resolve();

    assert.deepEqual(JSON.parse(JSON.stringify(calls)), [["ContinueTrackedPointer", 40, 50, 8]]);
});

test("释放事件由窗口跟踪器独占并保证最后 move 先于 up", async () => {
    const { context, dispatch, frames } = createHarness();
    const calls = [];
    const releaseEvent = {
        pointerId: 9,
        clientX: 132,
        clientY: 94,
        defaultPrevented: false,
        propagationStopped: false,
        preventDefault() { this.defaultPrevented = true; },
        stopImmediatePropagation() { this.propagationStopped = true; },
    };
    const element = { setPointerCapture() {}, hasPointerCapture: () => false };
    const dotnet = { invokeMethodAsync: (...arguments_) => { calls.push(arguments_); return Promise.resolve(); } };

    dispatch("pointerdown", { pointerId: 9, clientX: 80, clientY: 70 });
    context.window.artsReportDesigner.startPointerTracking(element, dotnet, 9);
    dispatch("pointermove", { pointerId: 9, clientX: 132, clientY: 94, preventDefault() {} });
    dispatch("pointerup", releaseEvent);
    await Promise.resolve();
    await Promise.resolve();
    await new Promise(resolve => setImmediate(resolve));

    assert.equal(releaseEvent.defaultPrevented, true);
    assert.equal(releaseEvent.propagationStopped, true);
    assert.deepEqual(JSON.parse(JSON.stringify(calls)), [
        ["ContinueTrackedPointer", 132, 94, 9],
        ["EndTrackedPointer"],
    ]);
    assert.equal(frames.length, 1);
});

test("慢帧期间跳过积压的中间坐标，恢复后只绘制最新一帧并在释放时交付最终坐标", async () => {
    const { context, dispatch, frames } = createHarness();
    const calls = [];
    const pointer = x => ({ pointerId: 3, clientX: x, clientY: 55, preventDefault() {} });
    let complete;
    const blocked = new Promise(resolve => { complete = resolve; });
    const dotnet = {
        invokeMethodAsync(...args) {
            calls.push(args);
            if (calls.length === 1) return blocked;
        },
    };
    dispatch("pointerdown", pointer(10));
    context.window.artsReportDesigner.startPointerTracking({}, dotnet, 3);
    dispatch("pointermove", pointer(15));
    frames.shift()();
    await new Promise(resolve => setImmediate(resolve));
    for (let x = 16; x <= 80; x++) {
        dispatch("pointermove", pointer(x));
        frames.shift()?.();
    }
    assert.deepEqual(calls, [["ContinueTrackedPointer", 15, 55, 3]]);
    complete();
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(frames.length, 1);
    frames.shift()();
    dispatch("pointermove", pointer(95));
    dispatch("pointerup", pointer(98));
    await new Promise(resolve => setImmediate(resolve));
    assert.deepEqual(calls, [
        ["ContinueTrackedPointer", 15, 55, 3],
        ["ContinueTrackedPointer", 80, 55, 3],
        ["ContinueTrackedPointer", 98, 55, 3],
        ["EndTrackedPointer"],
    ]);
});

test("预览回调失败后仍提交松手位置，画布销毁则丢弃所有未交付回调", async () => {
    for (const disposed of [false, true]) {
        const { context, dispatch, frames } = createHarness();
        const calls = [];
        const element = {};
        const pointer = x => ({ pointerId: 4, clientX: x, clientY: 60, preventDefault() {} });
        let reject;
        const blocked = new Promise((_, fail) => { reject = fail; });
        const dotnet = {
            invokeMethodAsync(...args) {
                calls.push(args);
                if (calls.length === 1) return blocked;
            },
        };
        dispatch("pointerdown", pointer(10));
        context.window.artsReportDesigner.startPointerTracking(element, dotnet, 4);
        dispatch("pointermove", pointer(22));
        frames.shift()();
        await new Promise(resolve => setImmediate(resolve));
        dispatch("pointerup", pointer(49));
        if (disposed) context.window.artsReportDesigner.stopAllPointerTracking(element);
        reject(new Error("本帧失败"));
        await new Promise(resolve => setImmediate(resolve));
        const expected = [["ContinueTrackedPointer", 22, 60, 4]];
        if (!disposed) expected.push(["ContinueTrackedPointer", 49, 60, 4], ["EndTrackedPointer"]);
        assert.deepEqual(calls, expected);
    }
});

test("聚焦画布时阻止滚动以保留设计位置", () => {
    const { context } = createHarness();
    let focusOptions;
    const element = { focus(options) { focusOptions = options; } };

    context.window.artsReportDesigner.focusElement(element);

    // 选项对象由 vm 上下文创建，跨 Realm 时比较具体字段，避免原型不同造成误报。
    assert.equal(focusOptions?.preventScroll, true);
});

test("窗口接管后阻断画布重复移动并以松手位置完成快速拖动", async () => {
    const { context, dispatch } = createHarness();
    const calls = [];
    let stopped = false;
    const element = { setPointerCapture() {}, hasPointerCapture: () => false };
    const dotnet = { invokeMethodAsync: (...args) => { calls.push(args); return Promise.resolve(); } };
    dispatch("pointerdown", { pointerId: 12, clientX: 10, clientY: 20 });
    context.window.artsReportDesigner.startPointerTracking(element, dotnet, 12);
    dispatch("pointermove", { pointerId: 12, clientX: 30, clientY: 40,
        preventDefault() {}, stopImmediatePropagation() { stopped = true; } });
    dispatch("pointerup", { type: "pointerup", pointerId: 12, clientX: 90, clientY: 100 });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(stopped, true);
    assert.deepEqual(JSON.parse(JSON.stringify(calls)), [
        ["ContinueTrackedPointer", 90, 100, 12], ["EndTrackedPointer"],
    ]);
});

test("取消事件不会把组件跳到取消事件的默认零坐标", async () => {
    const { context, dispatch } = createHarness();
    const calls = [];
    const element = { setPointerCapture() {}, hasPointerCapture: () => false };
    const dotnet = { invokeMethodAsync: (...args) => { calls.push(args); return Promise.resolve(); } };
    dispatch("pointerdown", { pointerId: 13, clientX: 10, clientY: 20 });
    context.window.artsReportDesigner.startPointerTracking(element, dotnet, 13);
    dispatch("pointermove", { pointerId: 13, clientX: 60, clientY: 70, preventDefault() {} });
    dispatch("pointercancel", { type: "pointercancel", pointerId: 13, clientX: 0, clientY: 0 });
    await new Promise(resolve => setImmediate(resolve));
    assert.deepEqual(JSON.parse(JSON.stringify(calls)), [
        ["ContinueTrackedPointer", 60, 70, 13], ["EndTrackedPointer"],
    ]);
});

for (const ending of ["pointerup", "pointercancel"]) {
    test(`异步注册前 ${ending} 后的悬停不会覆盖最终拖动位置`, async () => {
        const { context, dispatch } = createHarness();
        const calls = [];
        const element = { setPointerCapture() {}, hasPointerCapture: () => false };
        const dotnet = { invokeMethodAsync: (...args) => { calls.push(args); return Promise.resolve(); } };
        dispatch("pointerdown", { pointerId: 14, clientX: 10, clientY: 20 });
        dispatch("pointermove", { pointerId: 14, clientX: 60, clientY: 70 });
        dispatch(ending, { type: ending, pointerId: 14,
            clientX: ending === "pointercancel" ? 0 : 80,
            clientY: ending === "pointercancel" ? 0 : 90 });
        // 用户松开后鼠标仍会移动，延迟注册只能重放本次拖动终点，不能采用悬停位置。
        dispatch("pointermove", { pointerId: 14, clientX: 500, clientY: 600 });
        context.window.artsReportDesigner.startPointerTracking(element, dotnet, 14);
        await new Promise(resolve => setImmediate(resolve));
        assert.deepEqual(JSON.parse(JSON.stringify(calls)), [
            ["ContinueTrackedPointer", ending === "pointercancel" ? 60 : 80,
                ending === "pointercancel" ? 70 : 90, 14],
            ["EndTrackedPointer"],
        ]);
    });
}
