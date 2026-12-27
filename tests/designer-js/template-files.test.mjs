import assert from "node:assert/strict";
import fs from "node:fs";
import vm from "node:vm";
import test from "node:test";

function setup(picker) {
    const window = { showSaveFilePicker: picker };
    vm.runInNewContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/template-files.js", "utf8"), { window });
    return window.artsReportFiles;
}

function recoverySetup(storage = new Map()) {
    const listeners = new Map();
    const window = {
        addEventListener: (name, callback) => listeners.set(name, callback),
        removeEventListener: name => listeners.delete(name),
        sessionStorage: {
            setItem: (key, value) => storage.set(key, value),
            getItem: key => storage.get(key) ?? null,
            removeItem: key => storage.delete(key)
        }
    };
    vm.runInNewContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/template-files.js", "utf8"), { window });
    return { api: window.artsReportFiles, listeners, window };
}

test("未保存时监听关闭事件，保存后解除且不重复注册", () => {
    const { api, listeners } = recoverySetup();
    api.setDirty(false);
    assert.equal(listeners.size, 0);
    api.setDirty(true);
    const callback = listeners.get("beforeunload");
    api.setDirty(true);
    assert.equal(listeners.get("beforeunload"), callback);
    let prevented = false;
    callback({ preventDefault: () => { prevented = true; } });
    assert.equal(prevented, true);
    api.setDirty(false);
    assert.equal(listeners.size, 0);
});

test("草稿仅显式保存，同页签刷新可读且不影响其他页签", () => {
    const storage = new Map();
    const first = recoverySetup(storage);
    assert.equal(first.api.loadDraft(), null);
    first.api.saveDraft('{"Name":"中文"}', "月报.frx");
    const reloaded = recoverySetup(storage);
    assert.equal(reloaded.api.loadDraft().content, '{"Name":"中文"}');
    assert.equal(reloaded.api.loadDraft().fileName, "月报.frx");
    assert.equal(recoverySetup().api.loadDraft(), null);
    reloaded.api.clearDraft();
    assert.equal(first.api.loadDraft(), null);
});

test("超限或配额失败保留上一份草稿并报告错误", () => {
    const { api, window } = recoverySetup();
    api.saveDraft("{}", "a.json");
    assert.throws(() => api.saveDraft("x".repeat(2 * 1024 * 1024 + 1), "a.json"), /超过/);
    window.sessionStorage.setItem = () => { throw new Error("quota"); };
    assert.throws(() => api.saveDraft("new", "a.json"), /quota/);
    assert.equal(api.loadDraft().content, "{}");
});

test("损坏或未知版本草稿拒绝恢复且不静默删除", () => {
    const storage = new Map([["ArtsReport.Recovery.v1", '{"version":99}']]);
    const { api } = recoverySetup(storage);
    assert.throws(() => api.loadDraft(), /无效/);
    assert.equal(storage.size, 1);
});

test("选择只授权目标，写入并成功关闭后才完成保存", async () => {
    const calls = [];
    let close;
    const api = setup(async () => ({ name: "月报.xml", createWritable: async () => ({
        write: async content => calls.push(content),
        close: () => new Promise(resolve => { close = resolve; }),
        abort: async () => calls.push("abort")
    }) }));
    const target = await api.choose("report.json");
    assert.equal(target.name, "月报.xml");
    assert.equal(calls.length, 0);
    let done = false;
    const saving = api.write(target.id, "<report/>").then(() => { done = true; });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(done, false);
    close();
    await saving;
    assert.deepEqual(calls, ["<report/>"]);
    api.release(target.id);
    await assert.rejects(api.write(target.id, "bad"), /失效/);
});

test("取消选择与不支持环境均不会尝试写入", async () => {
    assert.equal((await setup(undefined).choose("a.json")).status, "unsupported");
    const api = setup(async () => { throw Object.assign(new Error(), { name: "AbortError" }); });
    assert.equal((await api.choose("a.json")).status, "cancelled");
});

test("关闭失败必须向调用者报告并中止流", async () => {
    let aborted = false;
    const api = setup(async () => ({ name: "a.frx", createWritable: async () => ({
        write: async () => {}, close: async () => { throw new Error("disk full"); },
        abort: async () => { aborted = true; }
    }) }));
    const target = await api.choose("a.frx");
    await assert.rejects(api.write(target.id, "report"), /disk full/);
    assert.equal(aborted, true);
});

test("无效扩展名和权限拒绝不能伪装为取消或保存成功", async () => {
    await assert.rejects(setup(async () => ({ name: "a.exe" })).choose("a.json"), /文件名/);
    const api = setup(async () => ({ name: "a.json", createWritable: async () => { throw new Error("denied"); } }));
    const target = await api.choose("a.json");
    await assert.rejects(api.write(target.id, "report"), /denied/);
});
