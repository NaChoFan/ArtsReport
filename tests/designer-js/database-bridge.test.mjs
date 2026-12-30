import assert from "node:assert/strict";
import fs from "node:fs";
import test from "node:test";
import vm from "node:vm";

const hostBridgeJs = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/host-bridge.js", "utf8");

function createSandbox(fetchImpl) {
    const context = vm.createContext({
        window: {},
        crypto: { randomUUID: () => "11111111-2222-3333-4444-555555555555" },
        fetch: fetchImpl,
        setTimeout,
        clearTimeout,
        Uint8Array
    });
    vm.runInContext(hostBridgeJs, context);
    return context.window.artsReportHost;
}

test("artsReportHost.invokeDatabase 在桌面宿主启用时走 artsreport-db 消息桥并接收回执", async () => {
    const sent = [];
    const host = createSandbox(() => { throw new Error("桌面模式下不应调用 fetch"); });
    host.attach({ invokeMethodAsync: async () => true });
    const session = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    await host.enableSaving(session, message => {
        sent.push(message);
        setTimeout(() => {
            host.finishDatabase(session, message.id, JSON.stringify({ success: true, data: { message: "连接成功" } }), null);
        }, 0);
    });

    const raw = await host.invokeDatabase("test", JSON.stringify({ provider: "SQLiteDataConnection", connectionString: "Data Source=:memory:;" }));
    assert.equal(sent.length, 1);
    assert.equal(sent[0].type, "artsreport-db");
    assert.equal(sent[0].action, "test");
    assert.equal(sent[0].session, session);
    const parsed = JSON.parse(raw);
    assert.equal(parsed.success, true);
    assert.equal(parsed.data.message, "连接成功");

    const providersRaw = await host.invokeDatabase("providers", "{}");
    assert.equal(sent.length, 2);
    assert.equal(sent[1].action, "providers");
    assert.equal(JSON.parse(providersRaw).success, true);
});

test("artsReportHost.invokeDatabase 在独立 Web 模式下走同源 Server API 并处理 404 与非法动作", async () => {
    const calls = [];
    const host = createSandbox(async (url, init) => {
        calls.push({ url, method: init.method, body: init.body });
        if (url.endsWith("/tables")) {
            return { ok: false, status: 404, text: async () => "" };
        }
        return { ok: true, status: 200, text: async () => JSON.stringify({ success: true, data: { success: true } }) };
    });

    const okRaw = await host.invokeDatabase("test", '{"provider":"MySqlDataConnection"}');
    assert.equal(calls[0].url, "/api/designer/database/test");
    assert.equal(calls[0].method, "POST");
    assert.equal(JSON.parse(okRaw).success, true);

    const providersRaw = await host.invokeDatabase("providers", "{}");
    assert.equal(calls[1].url, "/api/designer/database/providers");
    assert.equal(calls[1].method, "POST");
    assert.equal(JSON.parse(providersRaw).success, true);

    await assert.rejects(() => host.invokeDatabase("tables", "{}"), /未启用数据连接代理接口/);
    await assert.rejects(() => host.invokeDatabase("drop", "{}"), /不支持的数据库操作/);
});
