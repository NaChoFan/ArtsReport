import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { test } from "node:test";

// 使用独立回环开发宿主与一次性浏览器上下文，运行时不向设备或业务服务提交请求。
const { chromium } = createRequire(import.meta.url)("playwright");
const url = new URL(process.env.ARTSREPORT_DESIGNER_URL || "http://127.0.0.1:51387/");
assert.ok(url.protocol === "http:" && ["localhost", "127.0.0.1", "[::1]"].includes(url.hostname)
    && url.pathname === "/" && !url.search && !url.hash && !url.username && !url.password);

test("空白稿从向导进入数据设置再返回，生成两行销售单并验证 F5 与可保存内容", async t => {
    const channel = process.env.ARTSREPORT_BROWSER_CHANNEL || (process.platform === "win32" ? "msedge" : undefined);
    const browser = await chromium.launch({ headless: true, channel });
    t.after(() => browser.close());
    const page = await browser.newPage({ viewport: { width: 1366, height: 768 } });
    page.setDefaultTimeout(15000);
    const errors = [];
    page.on("pageerror", error => errors.push(error.message));
    page.on("console", message => {
        if (message.type() !== "error") return;
        const endpoint = message.location().url;
        // 独立 WASM 开发服务器没有数据库代理。只有驱动探测的明确离线响应可以继续输入本地样本。
        if (endpoint === new URL("/api/designer/database/providers", url).href && /\b(404|405)\b/.test(message.text())) return;
        errors.push(message.text() + " " + endpoint);
    });
    page.on("dialog", dialog => dialog.accept());
    const button = (parent, name) => parent.getByRole("button", { name, exact: true });
    await page.goto(url.href);
    try {
        await page.locator(".designer-root[data-busy=false]").waitFor({ timeout: 90000 });
    } catch (error) {
        const detail = (await page.locator("body").innerText()).slice(0, 400);
        throw new Error("设计器启动异常 " + JSON.stringify({ detail, errors: errors.slice(0, 5) }), { cause: error });
    }
    await button(page, "文件").click();
    await button(page, "新建空白").click();
    await button(page, "报表向导").click();
    const wizard = page.getByRole("dialog", { name: "报表向导" });
    await button(wizard, "添加或配置数据源").click();
    const settings = page.getByRole("dialog", { name: "报表设置" });
    await settings.getByRole("tab", { name: /数据源/ }).waitFor();
    await page.keyboard.press("Escape");
    await settings.waitFor({ state: "hidden" });
    await button(wizard, "填入销售示例").click();
    await button(wizard, "识别字段").click();
    await button(wizard, "下一步").click();
    await wizard.getByLabel("求和字段").selectOption("金额");
    await button(wizard, "生成报表页").click();
    await wizard.waitFor({ state: "hidden" });
    await page.keyboard.press("F5");
    const body = page.frameLocator(".preview-panel iframe").locator("body");
    await body.getByText(/合计\s*42/).first().waitFor();
    const text = await body.innerText();
    assert.match(text, /笔记本/);
    assert.match(text, /签字笔/);
    await button(page, "返回设计").click();
    // 走公开宿主导出接口，检查样本未被持久化并保留可重新使用的明细定义。
    const template = await page.evaluate(() => window.artsReportHost.export("wizard.artsreport.json"));
    assert.doesNotMatch(template, /笔记本|签字笔/);
    const saved = JSON.parse(template);
    assert.equal(saved.dataSources.length, 1);
    assert.equal(saved.dataSources[0].fields.length, 3);
    assert.equal(saved.totals.length, 1);
    assert.doesNotMatch(JSON.stringify(saved), /笔记本|签字笔/);
    // 用原模板和另一批获准的行重开，避免首份样本或首次排版被误当作新数据。
    const replacement = JSON.stringify({
        version: 1,
        dataSources: { [saved.dataSources[0].name]: [{ 商品: "文件夹", 数量: 1, 金额: 26 }] }
    });
    assert.ok(await page.evaluate(([content, sample]) =>
        window.artsReportHost.openWithPreviewData(content, "wizard.artsreport.json", sample), [template, replacement]));
    await page.keyboard.press("F5");
    await body.getByText(/合计\s*26/).first().waitFor();
    assert.match(await body.innerText(), /文件夹/);
    assert.doesNotMatch(await body.innerText(), /笔记本|签字笔/);
    assert.deepEqual(errors, []);
});
