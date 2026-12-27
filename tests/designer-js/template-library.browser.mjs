import { test } from "node:test";
import { strict as assert } from "node:assert";
import { createRequire } from "node:module";
import { readFileSync } from "node:fs";
import { extname } from "node:path";

const { chromium } = createRequire(import.meta.url)("playwright");
const root = new URL("../../src/ArtsReport.Designer.WebAssembly/", import.meta.url);

// 只读本机构建的 WASM 资源，模拟同源 API。测试不启动或写入用户的真实模板库。
async function openPage(t, handleApi, query = "") {
    const channel = process.env.ARTSREPORT_BROWSER_CHANNEL || (process.platform === "win32" ? "msedge" : undefined);
    const browser = await chromium.launch({ headless: true, channel });
    t.after(() => browser.close());
    const page = await browser.newPage();
    const errors = [];
    page.on("pageerror", e => errors.push(e.message));
    page.on("console", m => { if (m.type() === "error" && !m.text().includes("409")) errors.push(m.text()); });
    t.after(() => assert.deepEqual(errors, []));
    await page.route("**/*", route => {
        const req = route.request(), url = new URL(req.url());
        if (url.origin !== "https://designer.invalid") return route.abort();
        if (url.pathname.startsWith("/api/")) return handleApi(route, req, url);
        const path = url.pathname === "/" ? "index.html" : url.pathname.substring(1);
        assert.ok(!path.includes(".."));
        const dir = path.startsWith("_framework/") ? "bin/Debug/net8.0/wwwroot/" : "wwwroot/";
        const mime = { ".html": "text/html; charset=utf-8", ".json": "application/json", ".js": "text/javascript", ".css": "text/css", ".wasm": "application/wasm" };
        return route.fulfill({ contentType: mime[extname(path)] || "application/octet-stream", body: readFileSync(new URL(dir + path, root)) });
    });
    await page.goto("https://designer.invalid/" + query, { timeout: 90000 });
    await page.locator(".designer-root .band-surface").first().waitFor({ timeout: 90000 });
    page.setDefaultTimeout(20000);
    return page;
}

test("连接服务端后单画布保存、发布、恢复、并发保护及删除", async t => {
    let revisions = [], published = 0, conflict = false;
    const seen = [];
    const page = await openPage(t, (route, req, url) => {
        const path = url.pathname.replace(/^\/api\/templates/, "");
        const result = json => route.fulfill({ json });
        if (path === "/capabilities") return result({ enabled: true, requiresToken: true });
        assert.equal(req.headers().authorization, "Bearer test-token");
        seen.push(req.method() + " " + path);
        if (path === "") return result(revisions.slice(-1));
        if (path === "/REG/versions") return result(revisions);
        if (path === "/REG/versions/1") return result(revisions[0]);
        if (path === "/REG/publish") {
            published = req.postDataJSON().expectedVersion;
            revisions.at(-1).publishedVersion = published;
            return result(revisions.at(-1));
        }
        assert.equal(path, "/REG");
        if (req.method() === "GET") return result(revisions.at(-1));
        if (req.method() === "DELETE") {
            assert.equal(url.searchParams.get("expectedVersion"), String(revisions.length));
            revisions = [];
            return route.fulfill({ status: 204 });
        }
        const data = req.postDataJSON();
        assert.equal(data.expectedVersion, revisions.length);
        if (conflict) return route.fulfill({ status: 409, json: { message: "模板已被他人修改" } });
        revisions.push({ ...data, version: revisions.length + 1, publishedVersion: published, updatedAt: new Date().toISOString(), code: "REG" });
        return result(revisions.at(-1));
    }, "?templates=1");

    const dialog = page.getByRole("dialog", { name: "服务端模板库" });
    const click = name => dialog.getByRole("button", { name, exact: true }).click();
    const open = () => page.getByRole("button", { name: "模板库", exact: true }).click();
    const save = () => page.locator("[data-designer-command=save]").click();
    await dialog.getByLabel("访问令牌").fill("test-token");
    await click("连接");
    await click("将当前报表入库");
    await dialog.getByLabel("模板名称").fill("挂号单");
    await dialog.getByLabel("模板编码").fill("REG");
    await dialog.getByLabel("模板分类").fill("门诊");
    await click("保存草稿");
    await dialog.waitFor({ state: "hidden" });
    assert.equal(revisions[0].category, "门诊");
    assert.equal(revisions[0].fileName, "report.artsreport.json");
    assert.equal(typeof JSON.parse(revisions[0].content), "object");
    assert.ok(!revisions[0].content.includes("test-token"));

    await open();
    await dialog.getByLabel("搜索服务端模板").fill("不存在");
    await dialog.getByText(/未找到匹配的模板/).waitFor();
    await dialog.getByLabel("搜索服务端模板").fill("门诊");
    page.once("dialog", evt => evt.accept());
    await click("发布");
    await dialog.getByText("已发布", { exact: true }).waitFor();
    assert.equal(published, 1);
    await click("打开");
    await dialog.waitFor({ state: "hidden" });
    await save();
    await page.locator(".document-title").filter({ hasText: "v2" }).waitFor();
    await open();
    await click("历史");
    await dialog.getByRole("button", { name: "恢复到画布" }).first().click();
    await page.locator(".designer-root[data-report-dirty=true]").waitFor();
    await open();
    await click("编辑当前模板信息");
    assert.equal(await dialog.getByLabel("模板编码").inputValue(), "REG");
    assert.equal(await dialog.getByLabel("模板编码").isEditable(), false);
    await dialog.getByLabel("模板名称").fill("新版挂号单");
    await dialog.getByLabel("模板分类").fill("挂号窗口");
    await click("保存草稿");
    await page.locator(".document-title").filter({ hasText: "v3" }).waitFor();
    assert.equal(revisions.length, 3);
    assert.equal(revisions[2].name, "新版挂号单");
    assert.equal(revisions[2].category, "挂号窗口");
    assert.equal(revisions[2].expectedVersion, 2);
    assert.equal(revisions[2].publishedVersion, 1);

    conflict = true;
    await open();
    await click("编辑当前模板信息");
    await dialog.getByLabel("模板名称").fill("冲突版本");
    await click("保存草稿");
    await dialog.locator("[role=alert]").filter({ hasText: "模板已被他人修改" }).waitFor();
    assert.equal(await dialog.getByLabel("模板名称").inputValue(), "冲突版本");
    assert.match(await page.locator(".document-title").textContent(), /新版挂号单/);
    assert.equal(seen.filter(r => r === "PUT /REG").length, 4);
    await click("关闭模板库");
    await open();
    await dialog.getByLabel("搜索服务端模板").fill("");
    page.once("dialog", evt => evt.accept());
    await click("删除");
    await dialog.getByText(/模板库还没有报表/).waitFor();
    assert.equal(revisions.length, 0);
    assert.equal(await page.locator(".designer-root").getAttribute("data-report-dirty"), "true");
});

test("无 Server 的 WASM 保留本地文件对话框", async t => {
    const page = await openPage(t, route => route.fulfill({ contentType: "text/html", body: "<html/>" }));
    await page.evaluate(() => { window.showSaveFilePicker = undefined; });
    await page.locator("[data-designer-command=save]").click();
    await page.getByRole("dialog", { name: "下载模板" }).waitFor();
    assert.equal(await page.locator(".template-library-entry").count(), 0);
});
