import { test } from "node:test";
import { spawn } from "node:child_process";
import { readFile } from "node:fs/promises";
import { once } from "node:events";
import { fileURLToPath } from "node:url";
import { createRequire } from "node:module";
import assert from "node:assert/strict";

const { chromium } = createRequire(import.meta.url)("playwright");

// 使用真实 Web 示例，端口交给系统分配。只允许本机页面，任何打印请求都会令测试失败。
test("Web 子目录示例支持设计、保存、F5、宿主预览、浏览器打印和重载恢复", { timeout: 180000 }, async t => {
    const assembly = process.env.ARTSREPORT_WEB_DLL ??
        fileURLToPath(new URL("../../demo/Web/bin/Release/net8.0/Demo.Web.dll", import.meta.url));
    const environment = { ...process.env };
    delete environment.NUGET_API_KEY;
    const server = spawn("dotnet", [assembly, "--urls", "http://127.0.0.1:0", "--PathBase", "/erp/reports"],
        { env: environment, windowsHide: true, stdio: ["ignore", "pipe", "pipe"] });
    t.after(async () => {
        if (server.exitCode !== null || server.signalCode !== null) return;
        const done = once(server, "exit");
        server.kill();
        await done;
    });
    const origin = await new Promise((resolve, reject) => {
        let log = "";
        const timer = setTimeout(() => reject(new Error("Web 示例启动超时")), 20000);
        const failed = error => { clearTimeout(timer); reject(error); };
        server.once("error", failed);
        server.once("exit", code => failed(new Error("Web 主机提前退出 " + code)));
        server.stderr.resume();
        server.stdout.on("data", chunk => {
            log = (log + chunk).slice(-2048);
            const address = log.match(/http:\/\/127\.0\.0\.1:\d+(?=\s)/);
            if (address) { clearTimeout(timer); resolve(address[0]); }
        });
    });
    const channel = process.env.ARTSREPORT_BROWSER_CHANNEL || (process.platform === "win32" ? "msedge" : undefined);
    const browser = await chromium.launch({ headless: true, channel });
    t.after(() => browser.close());
    const page = await browser.newPage({ viewport: { width: 1440, height: 960 } });
    page.setDefaultTimeout(32000);
    const errors = [];
    const requests = [];
    page.on("pageerror", error => errors.push(error.message));
    await page.route("**/*", async route => {
        const url = new URL(route.request().url());
        if (url.origin !== origin || url.pathname.endsWith("/api/print")) {
            errors.push("禁止访问 " + url.pathname);
            return route.abort();
        }
        if (route.request().method() === "POST") requests.push(url.pathname);
        await route.continue();
    });
    // 自动化走浏览器的下载分支，不调用系统文件选择器。
    await page.addInitScript(() => {
        window.showSaveFilePicker = undefined;
        // 只替代打印对话框的调用，验证提交当下的页面内容，不向系统打印队列发作业。
        document.addEventListener("load", event => {
            if (event.target.id !== "pages") return;
            const preview = event.target.contentWindow;
            preview.print = () => { window.printedReport = preview.document.body.innerText; };
        }, true);
    });
    await page.goto(origin + "/erp/reports/");
    const preview = async () => {
        await page.locator("#preview").click();
        const sheet = page.frameLocator("#pages").locator("body");
        await sheet.getByText(/42\.00/).first().waitFor();
        assert.match(await sheet.innerText(), /精装笔记本/);
        assert.match(await sheet.innerText(), /中性签字笔/);
    };
    const design = async () => {
        await page.locator("#design").click();
        await page.locator("#status").filter({ hasText: "在设计器中保存文件" }).waitFor();
    };
    await preview();
    await design();
    const frame = page.frameLocator("#designer iframe");
    await frame.locator(".designer-root[data-busy=false]").waitFor();
    await frame.getByRole("button", { name: "文件", exact: true }).focus();
    await page.keyboard.press("F5");
    await frame.frameLocator(".preview-panel iframe").getByText(/42\.00/).first().waitFor();
    await frame.getByRole("button", { name: "返回设计", exact: true }).click();
    await frame.locator("[data-designer-command=save]").click();
    const dialog = frame.getByRole("dialog", { name: "下载模板" });
    const downloaded = page.waitForEvent("download");
    await dialog.getByRole("button", { name: "下载", exact: true }).click();
    const file = await downloaded;
    assert.equal(file.suggestedFilename(), "hello.artsreport.json");
    const saved = JSON.parse(await readFile(await file.path(), "utf8"));
    assert.ok(saved.dataSources.some(source => source.name === "Items"));
    assert.doesNotMatch(JSON.stringify(saved), /精装笔记本|中性签字笔/);
    await dialog.getByRole("button", { name: "关闭", exact: true }).click();
    await preview();
    await page.locator("#print").click();
    await page.waitForFunction(() => typeof window.printedReport === "string");
    const printed = await page.evaluate(() => window.printedReport);
    assert.match(printed, /精装笔记本/);
    assert.match(printed, /中性签字笔/);
    assert.match(printed, /42\.00/);
    await design();
    await page.locator("#designer iframe").evaluate(el => el.contentWindow.location.reload());
    await page.locator("#status").filter({ hasText: "设计器已重载" }).waitFor();
    await design();
    await preview();
    assert.equal(requests.filter(p => p === "/erp/reports/api/design").length, 2);
    assert.equal(requests.filter(p => p === "/erp/reports/api/preview").length, 4);
    assert.deepEqual(errors, []);
});
