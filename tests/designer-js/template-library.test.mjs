import assert from "node:assert/strict";
import fs from "node:fs";
import vm from "node:vm";
import { test } from "node:test";

const root = "src/ArtsReport.Designer.WebAssembly/";
const script = fs.readFileSync(root + "wwwroot/host-bridge.js", "utf8");

function createBridge(search = "", frame = false) {
    const window = { location: { search } };
    window.top = frame ? {} : window;
    window.self = window;
    const calls = [], replies = [];
    async function fetch(url, init) {
        calls.push({ url, ...init });
        const [status, data] = replies.shift();
        return new Response(data && JSON.stringify(data), { status });
    }
    vm.runInNewContext(script, { window, fetch, URLSearchParams, AbortSignal });
    return { calls, replies, host: window.artsReportHost, library: window.artsReportLibrary };
}

test("设计器只保留单报表页面及模板库入口，独立和嵌入场景不依赖服务端", async () => {
    const shell = fs.readFileSync(root + "Components/DesignerShell.razor", "utf8");
    assert.doesNotMatch(shell, /workspace\.html|多文档工作区/);
    assert.match(shell, /服务端模板库/);
    assert.match(shell, /新建页面/);
    const embedded = createBridge("", true);
    assert.equal(await embedded.library.discover(), null);
    assert.equal(embedded.calls.length, 0);
    const { library, replies } = createBridge();
    replies.push([404, {}], [200, "<!doctype html>"]);
    assert.equal(await library.discover(), null);
    assert.equal(await library.discover(), null);
});

test("显式编码打开服务端模板，增删改发布与历史都按原始版本传递", async () => {
    const { calls, replies, library } = createBridge("?templateCode=OP_REGISTER", true);
    replies.push([200, { enabled: true, requiresToken: true }], [200, []], [200, {}], [200, {}], [200, []], [200, {}], [204]);
    const info = await library.discover();
    assert.equal(info.requiresToken, true);
    assert.equal(info.code, "OP_REGISTER");
    await library.list("example");
    await library.save(info.code, "挂号", "门诊", "{}", "reg.json", 0);
    await library.publish(info.code, 1);
    await library.history(info.code);
    await library.get(info.code, 1);
    await library.remove(info.code, 2);
    assert.deepEqual(calls.map(c => c.method + " " + c.url), [
        "GET /api/templates/capabilities",
        "GET /api/templates",
        "PUT /api/templates/OP_REGISTER",
        "POST /api/templates/OP_REGISTER/publish",
        "GET /api/templates/OP_REGISTER/versions",
        "GET /api/templates/OP_REGISTER/versions/1",
        "DELETE /api/templates/OP_REGISTER?expectedVersion=2"
    ]);
    assert.deepEqual(JSON.parse(calls[2].body), { name: "挂号", category: "门诊", content: "{}", fileName: "reg.json", expectedVersion: 0 });
    assert.deepEqual(JSON.parse(calls[3].body), { expectedVersion: 1 });
    for (const call of calls.slice(1)) {
        assert.equal(call.mode, "same-origin");
        assert.equal(call.redirect, "error");
        assert.equal(call.headers.Authorization, "Bearer example");
    }
    for (const code of ["../bad", "", "CAPABILITIES", "invalid?", "A".repeat(65)])
        assert.throws(() => library.get(code, 0), /模板编码/);
    assert.equal(calls.length, 7);
});

test("冲突不重试，管理授权仅供同源模板及数据库代理，权限失效后清空", async () => {
    const { calls, replies, library, host } = createBridge();
    replies.push([200, []], [409, { message: "保存冲突" }], [200, {}], [401, {}], [200, {}]);
    await library.list("session-only");
    await assert.rejects(library.save("REG", "挂号", "", "{}", "reg.json", 1), /保存冲突/);
    assert.equal(calls.length, 2);
    await host.invokeDatabase("test", "{}");
    assert.equal(calls[2].headers.Authorization, "Bearer session-only");
    assert.equal(calls[2].redirect, "error");
    assert.equal(calls[2].mode, "same-origin");
    await assert.rejects(library.get("REG", 0), /访问令牌/);
    await host.invokeDatabase("test", "{}");
    assert.equal(calls[4].headers.Authorization, undefined);
});
