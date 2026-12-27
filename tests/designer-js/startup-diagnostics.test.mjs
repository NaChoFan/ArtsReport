import assert from "node:assert/strict";
import fs from "node:fs";
import test from "node:test";
import vm from "node:vm";

function createElement(tagName) {
    return {
        tagName,
        children: [],
        get firstElementChild() { return this.children[0]; },
        textContent: "",
        append(...children) { this.children.push(...children); },
        replaceChildren(...children) { this.children = children; this.textContent = ""; },
        addEventListener(name, handler) { this[`on${name}`] = handler; },
    };
}

test("WASM 启动超时会替换永久加载占位并提供重试入口", () => {
    const listeners = new Map();
    const timers = [];
    const app = createElement("div");
    app.append({ id: "designer-loading" });
    const document = {
        getElementById: id => id === "app" ? app : null,
        createElement,
    };
    const window = {
        document,
        location: { reload() {} },
        addEventListener(name, handler) { listeners.set(name, handler); },
        removeEventListener() {},
        setTimeout(handler) { timers.push(handler); return timers.length; },
    };
    const context = { window, document, Map, Set, Array, Number, Math, Promise, Error, String };
    vm.createContext(context);
    vm.runInContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8"), context);

    assert.equal(timers.length, 1);
    timers[0]();

    const panel = app.children[0];
    assert.equal(panel.className, "designer-startup-error");
    assert.equal(panel.children[0].textContent, "设计器启动失败");
    assert.match(panel.children[1].textContent, /15 秒/);
    assert.equal(panel.children.at(-1).textContent, "重新加载设计器");
});

test("WASM 全局异常会显示原始错误而不注入 HTML", () => {
    const listeners = new Map();
    const app = createElement("div");
    app.append({ id: "designer-loading" });
    const document = { getElementById: () => app, createElement };
    const window = {
        document,
        location: { reload() {} },
        addEventListener(name, handler) { listeners.set(name, handler); },
        removeEventListener() {},
        setTimeout() { return 1; },
    };
    const context = { window, document, Map, Set, Array, Number, Math, Promise, Error, String };
    vm.createContext(context);
    vm.runInContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8"), context);

    listeners.get("unhandledrejection")({ reason: new Error("download runtime failed") });

    const details = app.children[0].children.find(child => child.tagName === "pre");
    assert.match(details.textContent, /download runtime failed/);
    assert.equal(details.children.length, 0);
});

test("工作区就绪后，超时和运行期错误不能替换含加载文案的报表", () => {
    const app = createElement("div");
    const workspace = createElement("div");
    app.append(workspace);
    app.textContent = "正在加载设计器";
    const listeners = {};
    let timeout;
    const document = { getElementById: () => app, createElement };
    const window = {
        document,
        addEventListener(name, handler) { listeners[name] = handler; },
        setTimeout(handler) { timeout = handler; },
    };
    vm.runInNewContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8"), { window, document });
    timeout();
    listeners.error({ message: "运行期异常" });
    assert.equal(app.firstElementChild, workspace);
});
