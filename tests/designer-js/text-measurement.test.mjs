import assert from "node:assert/strict";
import fs from "node:fs";
import test from "node:test";
import vm from "node:vm";

function create(measure = () => ({ width: 96, fontBoundingBoxAscent: 18, fontBoundingBoxDescent: 6 })) {
    const calls = [], fonts = [];
    const canvas = { measureText(text) { calls.push(text); return measure(text); }, set font(value) { fonts.push(value); } };
    let count = 0;
    const document = { fonts: { status: "loaded" }, createElement(tag) { assert.equal(tag, "canvas"); count++; return { getContext(kind) { assert.equal(kind, "2d"); return canvas; } }; } };
    document.documentElement = { lang: "zh-CN" };
    const window = { devicePixelRatio: 3 };
    vm.runInNewContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/text-measurement.js", "utf8"), { window, document, setTimeout, clearTimeout });
    return { api: window.artsReportText, document, canvas, calls, fonts, count: () => count };
}

test("数据带按设计器语言执行拼音排序，忽略大小写并区分重音", () => {
    const { compare } = create().api;
    assert.deepEqual(["Čeština", "中文", "日本語"].sort(compare), ["日本語", "中文", "Čeština"]);
    assert.equal(compare("Alpha", "alpha"), 0);
    assert.notEqual(compare("Čeština", "Cestina"), 0);
});

test("浏览器整串CSS像素换算毫米且粗斜体/带引号字体不受DPR影响", () => {
    const host = create();
    const actual = host.api.measure("AV中😀", { fontSize: 18, fontFamily: 'A "B"', bold: true, italic: true });
    assert.equal(actual.width, 25.4);
    assert.equal(actual.ascent, 18 * 25.4 / 96);
    assert.equal(host.fonts[0], "10px sans-serif");
    assert.equal(host.fonts[1], String.raw`italic bold 24px "A \"B\"", sans-serif`);
    assert.equal(host.canvas.textBaseline, "alphabetic");
    assert.deepEqual(host.calls, ["AV中😀"]);
});

test("首选字体框不够时采用实际回退墨迹包络，缺失字体框时用真实探针", () => {
    const host = create(text => text === "Mg" ? { width: 16, actualBoundingBoxAscent: 9, actualBoundingBoxDescent: 3 }
        : { width: 10, actualBoundingBoxAscent: text ? 15 : 0, actualBoundingBoxDescent: text ? 5 : 0 });
    const actual = host.api.measure("中", { fontSize: 12 });
    assert.equal(actual.ascent, 15 * 25.4 / 96); assert.equal(actual.descent, 5 * 25.4 / 96);
    const empty = host.api.measure("", { fontSize: 12 });
    assert.equal(empty.leading, 4 * 25.4 / 96);
    assert.deepEqual(host.calls, ["中", "Mg", "", "Mg"]);
});

test("字体加载中拒绝生成过期尺寸，完成后可重试且不缓存旧宽度", () => {
    let width = 20; const host = create(() => ({ width, fontBoundingBoxAscent: 10, fontBoundingBoxDescent: 3 }));
    host.document.fonts.status = "loading";
    assert.throws(() => host.api.measure("a", { fontSize: 12 }), /字体正在加载/); assert.equal(host.count(), 0);
    host.document.fonts.status = "loaded"; const first = host.api.measure("a", { fontSize: 12 }).width;
    width = 40; assert.equal(host.api.measure("a", { fontSize: 12 }).width, first * 2); assert.equal(host.count(), 1);
});

test("非法参数或无垂直能力不能发布NaN或静默按字号猜高度", () => {
    const host = create(() => ({ width: 2 }));
    for (const fontSize of [-1, NaN, Infinity, 0, Number.MAX_VALUE]) assert.throws(() => host.api.measure("a", { fontSize }), /字号/);
    assert.throws(() => host.api.measure("a", { fontSize: 12 }), /垂直指标/);
    const bad = create(() => ({ width: NaN, fontBoundingBoxAscent: 10, fontBoundingBoxDescent: 3 }));
    assert.throws(() => bad.api.measure("a", { fontSize: 12 }), /字体宽度/);
});

test("测量桥接脚本在WASM启动前加载且未插入可见元素", () => {
    const index = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/index.html", "utf8");
    assert.ok(index.indexOf("text-measurement.js") < index.indexOf("blazor.webassembly.js"));
    const source = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/text-measurement.js", "utf8");
    assert.doesNotMatch(source, /appendChild|innerHTML|\.focus\(/);
});

test("测量中触发字体加载也拒绝发布首帧回退宽度", () => {
    let host;
    host = create(() => { host.document.fonts.status = "loading"; return { width: 2, fontBoundingBoxAscent: 8, fontBoundingBoxDescent: 2 }; });
    assert.throws(() => host.api.measure("a", { fontSize: 12 }), /触发了字体加载/);
});

test("没有Canvas能力时返回可诊断错误，不退回字符数估算", () => {
    const host = create(); host.document.createElement = () => ({ getContext: () => null });
    assert.throws(() => host.api.measure("a", { fontSize: 12 }), /不支持Canvas/);
});

test("异步等待已开始的字体加载，期间不创建Canvas", async () => {
    const host = create(); let finish;
    host.document.fonts.status = "loading";
    host.document.fonts.ready = new Promise(resolve => { finish = resolve; });
    let done = false; const pending = host.api.prepare().then(() => { done = true; });
    await Promise.resolve(); assert.equal(done, false); assert.equal(host.count(), 0);
    host.document.fonts.status = "loaded"; finish(); await pending; assert.equal(done, true);
    assert.equal(host.api.measure("a", { fontSize: 12 }).width, 25.4);
});

test("ready完成不代表字体下载成功，等待中的face失败必须报告", async () => {
    const host = create(); const error = new Error("字体网络失败");
    host.document.fonts = { status: "loaded", ready: Promise.resolve(),
        *[Symbol.iterator]() { yield { status: "loading", loaded: Promise.reject(error) }; } };
    await assert.rejects(host.api.prepare(), failure => failure === error);
});

test("字体超时后可重新准备，不保留失败Promise或旧测量结果", async () => {
    const host = create(); host.document.fonts.status = "loading"; host.document.fonts.ready = new Promise(() => {});
    await assert.rejects(host.api.prepare(5), /超时/);
    host.document.fonts.status = "loaded"; host.document.fonts.ready = Promise.resolve();
    await host.api.prepare(100); assert.equal(host.count(), 0);
});

test("能力缺失仍可使用系统字体，非法超时和未稳定状态明确拒绝", async () => {
    const host = create(); host.document.fonts = undefined; await host.api.prepare();
    for (const timeout of [0, -1, Infinity, NaN]) await assert.rejects(host.api.prepare(timeout), /正有限/);
    host.document.fonts = { status: "loading", ready: Promise.resolve() };
    await assert.rejects(host.api.prepare(), /仍在加载/);
});

test("按报表字体族加载全部已注册字重和Unicode分片，不加载无关或不存在的字体", async () => {
    const host = create(); const calls = [];
    const faces = ["Report Font", '"Report Font"', "Other"]
        .map((family, index) => ({ family, status: "unloaded", load() { calls.push(index); return Promise.resolve(); } }));
    host.document.fonts = { status: "loaded", ready: Promise.resolve(), [Symbol.iterator]: () => faces.values() };
    await host.api.prepare(100, ["report font", "REPORT FONT", "Not installed"]);
    assert.deepEqual(calls, [0, 1]); assert.equal(host.count(), 0);
});

test("CSS字体族引号及转义与原文字体名称匹配，不把名称中的逗号当作多个字体", async () => {
    const host = create(); const calls = [];
    const names = [String.raw`"A \"B\""`, String.raw`'\4e2d 文'`, String.raw`X\,Y`, "A", "Y", '" Report "', "Report"];
    const faces = names.map((family, index) => ({ family, status: "unloaded", load() { calls.push(index); return Promise.resolve(); } }));
    host.document.fonts = { status: "loaded", ready: Promise.resolve(), [Symbol.iterator]: () => faces.values() };
    await host.api.prepare(100, ['A "B"', "中文", "X,Y", " Report "]);
    assert.deepEqual(calls, [0, 1, 2, 5]);
});

test("主动预加载也必须等待或报告失败，不因ready提前完成而发布成功", async () => {
    const host = create(); let finish; const loaded = new Promise(resolve => { finish = resolve; });
    host.document.fonts = { status: "loaded", ready: Promise.resolve(),
        *[Symbol.iterator]() { yield { family: "Report", status: "unloaded", load: () => loaded }; } };
    let done = false; const pending = host.api.prepare(100, ["Report"]).then(() => { done = true; });
    await Promise.resolve(); assert.equal(done, false); finish(); await pending;
    const error = new Error("selected font failed");
    host.document.fonts[Symbol.iterator] = function* () { yield { family: "Report", status: "error", load: () => Promise.reject(error) }; };
    await assert.rejects(host.api.prepare(100, ["Report"]), failure => failure === error);
});

test("非法字体族数组在触发任何下载前拒绝，永久未完成的预加载受统一超时控制", async () => {
    const host = create(); let calls = 0;
    host.document.fonts = { status: "loaded", ready: Promise.resolve(),
        *[Symbol.iterator]() { yield { family: "Report", status: "unloaded", load() { calls++; return new Promise(() => {}); } }; } };
    for (const families of ["Report", [""], [null], [5]]) await assert.rejects(host.api.prepare(5, families), /字体族/);
    assert.equal(calls, 0); await assert.rejects(host.api.prepare(5, ["Report"]), /超时/); assert.equal(calls, 1);
});
