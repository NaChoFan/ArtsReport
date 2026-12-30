import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { test } from "node:test";

// 由外部启动独立的 ASP.NET Core 设计器。测试只操作新建浏览器上下文中的空白模板，不保存文件。
const { chromium } = createRequire(import.meta.url)("playwright");
const url = new URL(process.env.ARTSREPORT_DESIGNER_URL || "http://127.0.0.1:51387/");
assert.ok(url.protocol === "http:" && ["localhost", "127.0.0.1", "[::1]"].includes(url.hostname)
    && url.pathname === "/" && !url.search && !url.hash && !url.username && !url.password, "仅允许本机独立设计器根地址");
const entry = readFileSync(new URL("../../src/ArtsReport.Designer.WebAssembly/wwwroot/index.html", import.meta.url), "utf8");
const build = entry.match(/name="artsreport-designer-build" content="([^"]+)"/)?.[1];
assert.ok(build, "入口文件缺少构建号");

function center(rect) {
    return [rect.x + rect.width / 2, rect.y + rect.height / 2];
}

async function openDesigner(t, viewport, beforeBoot) {
    const channel = process.env.ARTSREPORT_BROWSER_CHANNEL || (process.platform === "win32" ? "msedge" : undefined);
    const browser = await chromium.launch({ headless: true, channel });
    t.after(() => browser.close());
    const page = await browser.newPage({ viewport });
    page.setDefaultTimeout(15000);
    const errors = [];
    page.on("pageerror", error => errors.push(error.message));
    page.on("console", message => { if (message.type() === "error") errors.push(message.text()); });
    t.after(() => assert.deepEqual(errors, []));
    await page.route(requestUrl => requestUrl.origin !== url.origin, route => route.abort());
    if (beforeBoot) await beforeBoot(page);
    await page.goto(url.href, { timeout: 90000 });
    await page.locator(".designer-root[data-busy=false] .band-surface").nth(2).waitFor({ timeout: 90000 });
    const serverBuild = await page.locator('meta[name="artsreport-designer-build"]').getAttribute("content");
    const applicationBuild = (await page.locator(".designer-build-badge").textContent()).trim();
    assert.equal(serverBuild, build, "宿主入口与源码版本不一致");
    assert.equal(applicationBuild, build, "设计器程序集与入口版本不一致");
    assert.equal(await page.locator(".component-box").count(), 0, "需使用独立空白设计器");
    await page.evaluate(() => document.fonts.ready);
    return page;
}

async function openMeasuredCanvas(t) {
    const viewport = { width: 1366, height: 768 };
    return openDesigner(t, viewport, async page => {
        // 拦住首个运行时请求，在 WASM 接管 DOM 前检查首屏并统计真实画布的渲染回调。
        await page.route("**/_framework/blazor.boot.json*", async route => {
            try {
                const loading = page.locator("#designer-loading");
                await loading.waitFor();
                assert.deepEqual(await loading.boundingBox(), { x: 0, y: 0, ...viewport });
                assert.ok(await loading.locator(".loading-progress").isVisible());
                await page.evaluate(() => {
                    window.canvasRenders = 0;
                    const render = window.artsReportDesigner.renderPictureColorKeys;
                    window.artsReportDesigner.renderPictureColorKeys = function (...args) {
                        window.canvasRenders++;
                        return render.apply(this, args);
                    };
                });
            } finally {
                await route.continue();
            }
        }, { times: 1 });
    });
}

test("启动占位覆盖视口，空闲移动与滚动不重绘画布，Ctrl 滚轮只缩放一次", async t => {
    const page = await openMeasuredCanvas(t);
    assert.equal(await page.locator("#designer-loading").count(), 0);
    const band = page.locator(".band-surface").nth(1);
    await page.locator(".palette-tools").getByText("表格", { exact: true }).click();
    await band.click({ position: { x: 90, y: 42 } });
    await page.locator(".designer-table-preview td").nth(4).click();
    await page.locator("td.selected-table-cell").waitFor();
    const renders = await band.evaluate(element => {
        const start = window.canvasRenders;
        for (let i = 0; i < 60; i++) element.dispatchEvent(new PointerEvent("pointermove", { bubbles: true, clientX: i }));
        for (let i = 0; i < 30; i++) element.dispatchEvent(new WheelEvent("wheel", { bubbles: true, deltaY: 2 }));
        return { start, extra: window.canvasRenders - start };
    });
    assert.ok(renders.start > 0);
    assert.equal(renders.extra, 0);
    // 空格只切换平移模式，没有指针操作时不应触发画布重绘。
    await page.locator(".canvas-host").focus();
    const beforeSpace = await page.evaluate(() => window.canvasRenders);
    await page.keyboard.press("Space");
    assert.equal(await page.evaluate(() => window.canvasRenders), beforeSpace);
    const zoom = page.locator('.canvas-zoom-controls button[title="恢复 100%"]');
    assert.equal(await zoom.innerText(), "100%");
    await band.dispatchEvent("wheel", { ctrlKey: true, deltaY: -20 });
    await zoom.filter({ hasText: "110%" }).waitFor();
    await band.dispatchEvent("wheel", { ctrlKey: true, deltaY: 20 });
    await zoom.filter({ hasText: "100%" }).waitFor();
});

test("单击合并选中和捕获，方向键微移和撤销各刷新一次", async t => {
    const page = await openMeasuredCanvas(t);
    // 同一报表带上的单选只需绘制选区和结束捕获。一次微移和撤销各刷新一次，松键无需重画。
    const frx = '<Report><ReportPage Name="Form"><DataBand Name="Rows" Height="100" RowCount="1">'
        + '<TextObject Name="First" Text="A" Left="15" Top="12" Width="60" Height="24"/>'
        + '<TextObject Name="Second" Text="B" Left="100" Top="12" Width="60" Height="24"/>'
        + '</DataBand></ReportPage></Report>';
    assert.ok(await page.evaluate(xml => window.artsReportHost.open(xml, "selection.frx"), frx));
    const boxes = page.locator(".component-box");
    await boxes.first().click();
    const beforeClick = await page.evaluate(() => window.canvasRenders);
    await boxes.last().click();
    assert.match(await boxes.last().getAttribute("class"), /primary-selected/);
    assert.equal(await page.locator(".component-box.selected").count(), 1);
    assert.ok(await page.evaluate(() => window.canvasRenders) - beforeClick <= 2);
    await page.keyboard.press("ArrowLeft");
    assert.match(await boxes.first().getAttribute("class"), /primary-selected/);
    await page.keyboard.press("ArrowRight");
    assert.match(await boxes.last().getAttribute("class"), /primary-selected/);
    const left = () => boxes.last().evaluate(box => box.style.left);
    const original = await left();
    const beforeMove = await page.evaluate(() => window.canvasRenders);
    await page.keyboard.press("Control+ArrowRight");
    assert.notEqual(await left(), original);
    assert.equal(await page.evaluate(() => window.canvasRenders) - beforeMove, 1);
    await page.keyboard.press("Control+z");
    assert.equal(await left(), original);
    assert.equal(await page.evaluate(() => window.canvasRenders) - beforeMove, 2);
});

test("页面设置切换纸张大小和方向同步画布，手动改宽显示自定义并可逐步撤销", async t => {
    const page = await openDesigner(t, { width: 1680, height: 1050 });
    await page.getByRole("button", { name: "页面设置", exact: true }).click();
    const paper = page.locator(".inspector-panel .property-section").filter({ hasText: "纸张与边距" });
    const size = paper.getByLabel("纸张大小", { exact: true });
    const orientation = paper.getByLabel("纸张方向", { exact: true });
    const width = paper.getByLabel("宽度", { exact: true });
    const height = paper.getByLabel("高度", { exact: true });
    const undo = page.locator(".quick-access [data-designer-command=undo]");

    async function expectPaper(name, direction, w, h) {
        assert.deepEqual([await size.inputValue(), await orientation.inputValue(),
            Number(await width.inputValue()), Number(await height.inputValue())], [name, direction, w, h]);
        assert.equal(Number(await page.locator(".band-surface").first().getAttribute("data-report-width")), w);
    }

    await expectPaper("A4", "Portrait", 210, 297);
    await size.selectOption("A3");
    await expectPaper("A3", "Portrait", 297, 420);
    await orientation.selectOption("Landscape");
    await expectPaper("A3", "Landscape", 420, 297);
    await size.selectOption("A4");
    await expectPaper("A4", "Landscape", 297, 210);
    await width.fill("280");
    await width.press("Tab");
    await expectPaper("", "Landscape", 280, 210);
    await undo.click();
    await expectPaper("A4", "Landscape", 297, 210);
    await undo.click();
    await expectPaper("A3", "Landscape", 420, 297);
});

test("宿主提供订单数据和参数后可直接 F5，报表页签没有手动数据设置", async t => {
    const page = await openDesigner(t, { width: 1366, height: 768 });
    const template = readFileSync(new URL("../../demo/SqlParameters/orders.artsreport.json", import.meta.url), "utf8");
    const sample = JSON.stringify({
        version: 1,
        dataSources: { Items: [{ Name: "TEST-ORDER-ITEM", Quantity: 3, Amount: 12 }] },
        parameters: { OrderId: 9876, MinQuantity: 2 }
    });
    assert.ok(await page.evaluate(([content, data]) =>
        window.artsReportHost.openWithPreviewData(content, "orders.artsreport.json", data), [template, sample]));
    const settings = page.getByRole("button", { name: "预览数据设置", exact: true });
    assert.equal(await settings.count(), 0);
    await page.keyboard.press("F5");
    const body = page.frameLocator('iframe[title="报表预览"]').locator("body");
    await body.filter({ hasText: "TEST-ORDER-ITEM" }).waitFor();
    assert.match(await body.innerText(), /9876/);
    await page.keyboard.press("Escape");
    await page.locator(".preview-panel").waitFor({ state: "detached" });
    await page.locator(".ribbon-tabs").getByRole("button", { name: "报表", exact: true }).click();
    await page.locator("#ribbon-actions").getByRole("button", { name: "报表设置", exact: true }).waitFor();
    assert.equal(await settings.count(), 0);
    assert.equal(await page.locator('[data-designer-command="preview-data"], .preview-data-dialog').count(), 0);

    // 切换到没有数据源或参数的模板后，即使停留在报表页签也不再显示设置。
    assert.ok(await page.evaluate(() => window.artsReportHost.open('{"pages":[{"name":"Page1"}]}', "blank.json")));
    await page.locator("#ribbon-actions").getByRole("button", { name: "报表设置", exact: true }).waitFor();
    assert.equal(await settings.count(), 0);
});

test("独立 FRX 可用 F5 预览版式，宿主后续传入的记录只用于预览", async t => {
    const page = await openDesigner(t, { width: 1366, height: 768 });
    const frx = readFileSync(new URL("../../samples/fastreport/data-band-fields.frx", import.meta.url), "utf8")
        .replace(/\s+ArtsReport\.InlineJson='[^']*'/g, "");
    assert.ok(!frx.includes("InlineJson"));
    assert.ok(await page.evaluate(content => window.artsReportHost.open(content, "test.frx"), frx));
    const quick = page.locator(".quick-access");
    const preview = page.locator(".preview-panel");
    assert.equal(await page.locator(".ribbon-tabs").getByText("预览", { exact: true }).count(), 0);
    await quick.getByRole("button", { name: "校验", exact: true }).click();
    await page.keyboard.press("F5");
    await preview.getByText("版式预览", { exact: true }).waitFor();
    assert.doesNotMatch(await preview.innerText(), /报表 → 预览数据/);
    assert.equal(await preview.locator("a[download]").count(), 0);
    await page.keyboard.press("Escape");
    await preview.waitFor({ state: "detached" });
    await page.setViewportSize({ width: 390, height: 650 });
    await page.locator(".ribbon-tabs").getByRole("button", { name: "报表", exact: true }).click();
    await page.locator("#ribbon-actions").getByRole("button", { name: "报表设置", exact: true }).waitFor();
    assert.equal(await page.locator('[data-designer-command="preview-data"], .preview-data-dialog').count(), 0);
    const sample = JSON.stringify({ version: 1, dataSources: {
        基本信息: [{ 处方编号: "TEST-0001" }],
        处方明细: [{ 药品名称: "TEST-ITEM", 规格: "TEST-SIZE" }]
    }});
    assert.ok(await page.evaluate(async data => {
        const host = window.artsReportHost;
        return host.setPreviewData(data, await host.getPreviewDataScope());
    }, sample));
    await quick.getByRole("button", { name: "预览", exact: true }).click();
    const body = page.frameLocator('iframe[title="报表预览"]').locator("body");
    await body.filter({ hasText: "TEST-ITEM" }).waitFor();
    assert.match(await body.innerText(), /TEST-0001/);
    assert.equal(await body.locator('button, a[download]').count(), 0);
    await preview.getByRole("button", { name: "返回设计" }).click();
    assert.equal(await page.evaluate(() => window.artsReportHost.hasChanges()), false);
    assert.doesNotMatch(await page.evaluate(() => window.artsReportHost.export("test.frx")), /TEST-ITEM|TEST-0001|InlineJson/);
});

test("正式宿主下拖绘、拖放、连续移动、快速短拖、八向缩放与跨带撤销重做", async t => {
    const page = await openDesigner(t, { width: 1680, height: 1050 });
    const bands = page.locator(".band-surface");
    const header = await bands.nth(0).boundingBox();
    const data = await bands.nth(1).boundingBox();
    const scale = data.height / Number(await bands.nth(1).getAttribute("data-report-height"));
    const point = (band, x, y) => [band.x + x * scale, band.y + y * scale];
    const text = page.locator(".tool-button").filter({ has: page.getByText("文本", { exact: true }) });
    const picture = page.locator(".tool-button").filter({ has: page.getByText("图片", { exact: true }) });
    const undo = page.locator('.quick-access button[title*="撤销"]');
    const redo = page.locator('.quick-access button[title*="重做"]');
    const ghost = page.locator(".component-drag-ghost");
    t.diagnostic(`构建 ${build}，每毫米 ${scale.toFixed(3)} px，数据带 ${JSON.stringify(data)}`);

    // 每次从实际命中区域起拖，等待业务界面的状态变化，不依赖定时器猜测 WASM 回调时机。
    async function drag(from, to, preview) {
        await page.mouse.move(...from);
        await page.mouse.down();
        if (preview) {
            await page.mouse.move(...to, { steps: 4 });
            await preview();
        } else {
            // 快拖只发一次移动并立即释放，覆盖末帧在 pointerup 时才交付的情况。
            await page.mouse.move(...to);
        }
        await page.mouse.up();
        await page.locator(".component-drag-ghost, .component-create-preview, .component-operation-hud, .palette-pointer-ghost")
            .first().waitFor({ state: "hidden" });
    }

    // 由真实 DOM 边界核对位置和尺寸。网格取整后仅容许 CSS 边框及亚像素误差。
    async function expectBox(name, bandIndex, x, y, width, height) {
        const band = bands.nth(bandIndex);
        const [left, top] = point(await band.boundingBox(), x, y);
        const expected = { x: left, y: top, width: width * scale, height: height * scale };
        await page.waitForFunction(({ bandIndex, expected }) => {
            const rect = document.querySelectorAll(".band-surface")[bandIndex]
                ?.querySelector(".component-box.primary-selected")?.getBoundingClientRect();
            return rect && Object.keys(expected).every(key => Math.abs(expected[key] - rect[key]) < 2);
        }, { bandIndex, expected }).catch(async error => {
            const actual = await band.locator(".component-box.primary-selected").boundingBox({ timeout: 500 }).catch(() => null);
            throw new Error(`${name} 目标矩形 ${JSON.stringify(expected)}，实际 ${JSON.stringify(actual)}`, { cause: error });
        });
        const box = await band.locator(".component-box.primary-selected").boundingBox();
        t.diagnostic(`${name} ${JSON.stringify(box)}`);
        return center(box);
    }

    await text.click();
    await page.locator(".canvas-host.inserting-component").waitFor();
    await drag(point(data, 70, 30), point(data, 30, 20), async () => {
        await page.locator(".component-create-preview small").filter({ hasText: /宽 40.*高 10/ }).waitFor();
    });
    const start = await expectBox("反向拖绘文本", 1, 30, 20, 40, 10);
    await drag(start, point(data, 75, 30), async () => {
        await ghost.waitFor();
        await expectBox("连续移动预览", 1, 55, 25, 40, 10);
    });
    const moved = await expectBox("连续移动落点", 1, 55, 25, 40, 10);
    await drag(moved, point(data, 80, 30));
    const anchor = await expectBox("快速短拖", 1, 60, 25, 40, 10);
    const handles = page.locator(".component-selection-adorners .resize-handle");
    assert.equal(await handles.count(), 8);
    for (const direction of ["topleft", "top", "topright", "right", "bottomright", "bottom", "bottomleft", "left"]) {
        const dx = direction.includes("left") ? -5 : direction.includes("right") ? 5 : 0;
        const dy = direction.includes("top") ? -5 : direction.includes("bottom") ? 5 : 0;
        const handle = page.locator(".component-selection-adorners .resize-handle." + direction);
        const [x, y] = center(await handle.boundingBox());
        await drag([x, y], [x + dx * scale, y + dy * scale], () => page.locator(".component-operation-hud").waitFor());
        await expectBox(direction, 1, 60 + Math.min(0, dx), 25 + Math.min(0, dy), 40 + Math.abs(dx), 10 + Math.abs(dy));
        await undo.click();
        await expectBox("撤销 " + direction, 1, 60, 25, 40, 10);
    }

    await drag(anchor, point(header, 75, 10), async () => {
        await page.locator(".band-surface.drop-target[data-report-height='18']").waitFor();
        assert.match(await ghost.innerText(), /PageHeader1/);
    });
    await expectBox("跨带移入页眉", 0, 55, 5, 40, 10);
    await undo.click();
    await expectBox("撤销跨带", 1, 60, 25, 40, 10);
    await redo.click();
    await expectBox("重做跨带", 0, 55, 5, 40, 10);

    await drag(center(await picture.boundingBox()), point(data, 130, 10), async () => {
        await page.locator(".band-surface.palette-pointer-target").waitFor();
    });
    await expectBox("工具箱拖入图片", 1, 130, 10, 35, 24);
    assert.equal(await page.locator(".component-box").count(), 2);
    await undo.click();
    await bands.nth(1).locator(".component-box").waitFor({ state: "detached" });
    assert.equal(await page.locator(".component-box").count(), 1);
});

test("空白模板从右向左绘制横线、编辑点线、从下向上绘制竖线并撤销", async t => {
    const page = await openDesigner(t, { width: 1680, height: 1050 });
    const band = page.locator(".band-surface").nth(1);
    const area = await band.boundingBox();
    const scale = area.height / Number(await band.getAttribute("data-report-height"));
    const tool = page.locator(".palette-tools").getByText("直线", { exact: true });
    const selected = band.locator(".component-box.primary-selected .designer-line-preview line");
    const fields = page.locator(".inspector-panel input[data-component-geometry]");
    async function draw(x1, y1, x2, y2, count) {
        await tool.click();
        await page.locator(".canvas-host.inserting-component").waitFor();
        await page.mouse.move(area.x + x1 * scale, area.y + y1 * scale);
        await page.mouse.down();
        await page.mouse.move(area.x + x2 * scale, area.y + y2 * scale, { steps: 4 });
        await page.mouse.up();
        await band.locator(".designer-line-preview").nth(count - 1).waitFor({ state: "attached" });
        assert.equal(await band.locator(".component-selection-adorners .resize-handle").count(), 2);
        assert.equal(Number(await fields.nth(2).inputValue()), x2 - x1);
        assert.equal(Number(await fields.nth(3).inputValue()), y2 - y1);
        // SVG 的零轴没有面积，直接读实际变换后的端点，避免将命中余量当作线长。
        const ends = await selected.evaluate(line => {
            const matrix = line.getScreenCTM();
            return [1, 2].map(i => {
                const point = new DOMPoint(line["x" + i].baseVal.value, line["y" + i].baseVal.value).matrixTransform(matrix);
                return [point.x, point.y];
            });
        });
        assert.ok(Math.abs(Math.abs(ends[1][0] - ends[0][0]) - Math.abs(x2 - x1) * scale) < 1);
        assert.ok(Math.abs(Math.abs(ends[1][1] - ends[0][1]) - Math.abs(y2 - y1) * scale) < 1);
    }
    await draw(75, 10, 25, 10, 1);
    const panel = page.locator(".inspector-panel");
    await panel.getByLabel("线型", { exact: true }).selectOption("Dot");
    const width = panel.getByLabel("线宽（磅）", { exact: true });
    await width.fill("1.5");
    await width.blur();
    const color = panel.getByLabel("线条颜色色值", { exact: true });
    await color.fill("#226688");
    await color.blur();
    await band.locator('.designer-line-preview line[stroke="#226688"][stroke-width="2"][stroke-dasharray="2 2"]').waitFor({ state: "attached" });
    await draw(100, 30, 100, 5, 2);
    await page.locator(".quick-access [data-designer-command=undo]").click();
    await band.locator(".designer-line-preview").nth(1).waitFor({ state: "detached" });
    assert.equal(await band.locator(".designer-line-preview").count(), 1);
});

test("搜索、取消插入、功能区折叠、原位编辑与精确调整位置", async t => {
    const page = await openDesigner(t, { width: 1366, height: 768 });
    const canvas = page.locator(".canvas-host");
    const palette = page.locator(".palette-panel");
    const text = palette.locator(".tool-button").filter({ has: page.getByText("文本", { exact: true }) });
    const search = palette.locator(".panel-search input");
    const data = page.locator(".band-surface").nth(1);
    const insertHint = page.locator(".cancel-insert");
    const tools = palette.locator(".palette-tools .tool-button");
    assert.equal((await tools.first().boundingBox()).y, (await tools.nth(1).boundingBox()).y);
    await search.fill("交叉");
    assert.equal(await tools.count(), 1);
    await palette.locator(".dock-tabs").getByText("数据").click();
    assert.equal(await search.inputValue(), "");
    await search.fill("金额");
    await palette.locator(".dock-tabs").getByText("组件").click();
    assert.equal(await search.inputValue(), "交叉");
    await palette.locator(".search-clear").click();
    assert.equal(await search.inputValue(), "");
    await text.click();
    await insertHint.waitFor();
    await page.keyboard.press("Escape");
    await insertHint.waitFor({ state: "hidden" });
    await text.click();
    await text.click();
    await data.click({position:{x:100, y:42}});
    assert.equal(await page.locator(".component-box").count(), 0);
    await text.click();
    await insertHint.click();
    await text.click();
    await data.click({position:{x:100, y:42}});
    const box = page.locator(".component-box");
    await box.dblclick();
    const editor = page.locator(".component-inline-editor");
    await editor.fill("新标题");
    await editor.press("End");
    await editor.press("Shift+Enter");
    await page.keyboard.insertText("第二行");
    assert.equal(await editor.inputValue(), "新标题\n第二行");
    await editor.press("Enter");
    await canvas.locator("text=新标题").waitFor();
    await page.keyboard.press("Enter");
    assert.equal(await editor.inputValue(), "新标题\n第二行");
    await editor.fill("不提交");
    await editor.press("Escape");
    await canvas.locator("text=新标题").waitFor();
    assert.ok(await canvas.evaluate(el => el === document.activeElement));

    const filter = page.locator(".property-filter input");
    await filter.fill("不存在的属性");
    await page.locator(".property-filter-empty button").click();
    assert.equal(await filter.inputValue(), "");
    const left = page.locator("input[data-component-geometry]").first();
    const old = await left.inputValue();
    await left.fill("9999");
    await left.press("Enter");
    await page.locator(".property-grid [role=alert]").waitFor();
    assert.equal(await left.inputValue(), old);
    await left.fill("55");
    await left.press("Escape");
    assert.equal(await left.inputValue(), old);
    await left.fill("");
    await left.pressSequentially("12.125");
    await left.press("Enter");
    assert.equal(await left.inputValue(), "12.125");
    const band = await data.boundingBox();
    assert.ok(Math.abs((await box.boundingBox()).x - band.x - band.width * 12.125 / 210) < 1);
    await page.locator(".quick-access [data-designer-command=undo]").click();
    assert.equal(await left.inputValue(), old);
    await page.keyboard.press("Control+y");
    assert.equal(await left.inputValue(), "12.125");

    const height = (await canvas.boundingBox()).height;
    await page.locator(".ribbon-toggle").click();
    assert.ok((await canvas.boundingBox()).height > height);
    await page.locator(".shortcut-help").click();
    await page.locator(".shortcut-dialog[open]").waitFor();
    await page.keyboard.press("Escape");
    await page.locator(".ribbon-tabs .active").click();
    assert.equal((await canvas.boundingBox()).height, height);
    await box.click({modifiers:["Control"]});
    assert.equal(await page.locator(".primary-selected").count(), 0);
});

test("表格单击、双击、扩选、工具栏与菜单清空只作用于选区，撤销重做保留选区", async t => {
    const page = await openDesigner(t, { width: 1366, height: 768 });
    await page.locator(".palette-tools").getByText("表格", {exact:true}).click();
    await page.locator(".band-surface").nth(1).click({ position: {x:90, y:42} });
    const cells = page.locator(".designer-table-preview td");
    const selected = page.locator("td.selected-table-range, td.selected-table-cell");
    const clear = page.locator(".clipboard-group").getByText("清空", {exact:true});
    await cells.first().dblclick();
    const editor = page.locator(".structured-inline-editor");
    await editor.fill("数量");
    await editor.press("Enter");
    assert.equal((await cells.first().innerText()).trim(), "数量");
    await cells.nth(4).click({modifiers:["Shift"]});
    assert.equal(await selected.count(), 4);
    const original = await cells.allInnerTexts();
    await clear.click();
    await clear.click();
    assert.equal(await cells.count(), 6);
    assert.deepEqual(await selected.allInnerTexts(), ["","","",""]);
    await page.keyboard.press("Control+z");
    assert.deepEqual(await cells.allInnerTexts(), original);
    assert.equal(await selected.count(), 4);
    await page.keyboard.press("Control+y");
    assert.equal(await selected.count(), 4);
    await cells.nth(2).click({button:"right"});
    await page.locator(".component-context-menu").getByText("清空内容").click();
    assert.equal(await selected.count(), 1);
    assert.equal(await cells.nth(2).innerText(), "");
    assert.equal(await cells.nth(5).innerText(), original[5]);
    await page.keyboard.press("Escape");
    assert.equal(await selected.count(), 0);
    await page.keyboard.press("Delete");
    assert.equal(await cells.count(), 0);
    await page.keyboard.press("Control+z");
    assert.equal(await cells.count(), 6);
});
