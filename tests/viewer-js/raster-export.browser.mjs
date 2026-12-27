import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { after, before, test } from "node:test";

// 独立浏览器测试只读取生产脚本。页面、位图和 SVG 夹具都在内存生成。
const { chromium } = createRequire(import.meta.url)("playwright");
const script = readFileSync(new URL("../../src/ArtsReport.Designer.WebAssembly/wwwroot/raster-export.js", import.meta.url), "utf8");
let browser, page;
const requests = [];

before(async () => {
    const channel = process.env.ARTSREPORT_BROWSER_CHANNEL || (process.platform === "win32" ? "msedge" : undefined);
    browser = await chromium.launch({ headless: true, channel });
    page = await browser.newPage();
    await page.route("**/*", route => {
        requests.push(route.request().url());
        return route.abort();
    });
    await page.addScriptTag({ content: script });
});
after(async () => { await browser?.close(); });

for (const format of ["png", "jpeg", "webp", "bmp", "tiff", "rgba"]) {
    test(format + " 在纸张像素内保留文字、内嵌图片、底色与条码，窄页右侧及页后保留灰色间距", async () => {
        const result = await page.evaluate(async format => {
            const tile = document.createElement("canvas");
            tile.width = tile.height = 16;
            const brush = tile.getContext("2d");
            brush.fillStyle = "#18b428";
            brush.fillRect(0, 0, 16, 16);
            const image = tile.toDataURL();
            const html = '<!doctype html><html><head><title>测试</title><style>' +
                'body{margin:0;background:#f4f5f7;font-family:Arial,sans-serif}' +
                '.report-page{position:relative;margin:24px auto;background:#fff;box-shadow:0 2px 12px black;overflow:hidden}' +
                '.report-band{position:absolute;left:0;right:0;border-bottom:1px dashed red}' +
                '.report-component{position:absolute;box-sizing:border-box;overflow:hidden}' +
                '.barcode-object svg{width:100%;height:100%;display:block}' +
                '@media print{.report-component[data-printable=false]{display:none!important;}}</style></head><body>' +
                '<section class="report-page" style="width:199.2px;height:99.4px">' +
                '<div class="report-band" style="height:88px">' +
                '<div class="report-component" style="left:8px;top:8px;width:40px;height:40px;background:#cc142a"></div>' +
                '<div class="report-component" style="left:56px;top:8px;width:40px;height:40px"><img style="width:100%;height:100%" src="' + image + '"></div>' +
                '<div class="report-component barcode-object" style="left:112px;top:8px;width:80px;height:40px">' +
                '<svg viewBox="0 0 8 4" preserveAspectRatio="none"><rect width="8" height="4" fill="white"/>' +
                '<rect width="2" height="4" fill="black"/><rect x="4" width="2" height="4" fill="black"/></svg></div>' +
                '<div class="report-component" style="font-size:20px;left:8px;top:54px;width:184px;height:28px">' +
                '<a href="https://example.invalid/no-navigation">ABC 报表 &amp; 123</a></div></div></section>' +
                '<section class="report-page" style="width:120px;height:80px">' +
                '<span class="report-component" style="width:64px;height:64px;background-image:url(&quot;' + image + '&quot;);background-repeat:repeat"></span>' +
                '</section></body></html>';
            const bytes = await window.artsReportRaster.export(html, format, 200, 204);
            if (!(bytes instanceof Uint8Array)) throw new Error("没有返回字节数组");
            let pixels;
            if (format === "bmp" || format === "tiff" || format === "rgba") {
                if (bytes.length !== 200 * 204 * 4) throw new Error("RGBA 长度不符");
                pixels = bytes;
            } else {
                const decoded = await createImageBitmap(new Blob([bytes], { type: "image/" + format }));
                if (decoded.width !== 200 || decoded.height !== 204) throw new Error("编码后的图片尺寸不符");
                tile.width = 200;
                tile.height = 204;
                brush.drawImage(decoded, 0, 0);
                decoded.close();
                pixels = brush.getImageData(0, 0, 200, 204).data;
            }
            function color(x, y) {
                const pos = (y * 200 + x) * 4;
                return Array.from(pixels.slice(pos, pos + 4));
            }
            let letters = 0;
            for (let y = 54; y < 82; y++) {
                for (let x = 8; x < 180; x++) if (color(x, y)[0] < 100) letters++;
            }
            return {
                header: Array.from(bytes.slice(0, 12)),
                component: color(24, 24), picture: color(76, 24), bars: color(122, 26), space: color(142, 26),
                tile: color(32, 144), paper: color(96, 160), gutter: color(178, 148), seam: color(88, 106),
                tail: color(32, 199), band: color(2, 88), letters
            };
        }, format);
        if (format === "png") assert.deepEqual(result.header.slice(0, 4), [137, 80, 78, 71]);
        if (format === "jpeg") assert.deepEqual(result.header.slice(0, 2), [255, 216]);
        if (format === "webp") assert.equal(String.fromCharCode(...result.header.slice(8)), "WEBP");
        const tolerance = format === "jpeg" || format === "webp" ? 12 : 0;
        for (const [name, color] of Object.entries({
            component: [204, 20, 42], picture: [24, 180, 40], tile: [24, 180, 40], bars: [0, 0, 0],
            space: [255, 255, 255], paper: [255, 255, 255], band: [255, 255, 255],
            gutter: [238, 240, 243], seam: [238, 240, 243], tail: [238, 240, 243]
        })) {
            assert.ok([...color, 255].every((channel, i) => Math.abs(channel - result[name][i]) <= tolerance),
                name + " 颜色不符 " + JSON.stringify(result));
        }
        assert.ok(result.letters > 40, "文字没有绘制");
        assert.deepEqual(requests, []);
    });
}

test("布局层逐页整数像素消除 CSS 的舍入误差，保留原四参数调用和分页间距", async () => {
    const result = await page.evaluate(async () => {
        const html = '<section class="report-page" style="width:20px;height:10px"></section>' +
            '<section class="report-page" style="width:15px;height:8px"><div style="height:8px;background:red"></div></section>';
        const render = window.artsReportRaster.export;
        const legacy = await render(html, "bmp", 20, 42);
        const exact = await render(html, "bmp", 21, 43, [21, 11, 15, 8]);
        const typed = await render(html, "bmp", 21, 43, new Int32Array([21, 11, 15, 8]));
        const sample = (x, y) => Array.from(exact.slice((y * 21 + x) * 4, (y * 21 + x + 1) * 4));
        const rejected = [];
        for (const invalid of [[21, 11], [21, 11, 15.5, 8], [21, 11, 13, 8], [21, 12, 15, 7], [21, 11, 0, 8]]) {
            try { await render(html, "bmp", 21, 43, invalid); }
            catch (error) { rejected.push(error.message); }
        }
        return {
            oldLength: legacy.length, length: exact.length, same: exact.every((b, i) => b === typed[i]),
            firstEnd: sample(20, 10), gap: sample(1, 22), second: sample(1, 23), right: sample(15, 23),
            rejected
        };
    });
    assert.equal(result.oldLength, 20 * 42 * 4);
    assert.equal(result.length, 21 * 43 * 4);
    assert.equal(result.same, true);
    assert.deepEqual(result.firstEnd, [255, 255, 255, 255]);
    assert.deepEqual(result.gap, [238, 240, 243, 255]);
    assert.deepEqual(result.second, [255, 0, 0, 255]);
    assert.deepEqual(result.right, [238, 240, 243, 255]);
    assert.equal(result.rejected.length, 5);
});

test("断打首张按整像素切除越界的负坐标和粗描边，PNG 及 PDF 使用的 RGBA 都不影响第二张", async () => {
    const result = await page.evaluate(async () => {
        const sheet = '<section class="report-page" style="width:20px;height:12px;position:relative">' +
            '<div style="position:absolute;top:-2px;left:0;width:20px;height:14px;background:red"></div>' +
            '<div style="position:absolute;top:4px;left:0;width:20px;border-top:4px solid black"></div></section>';
        const render = window.artsReportRaster.export;
        const args = [20, 48, [20, 12, 20, 12], [6, 0]];
        const rgba = await render(sheet + sheet, "rgba", ...args);
        const png = await render(sheet + sheet, "png", ...args);
        const image = await createImageBitmap(new Blob([png], { type: "image/png" }));
        const canvas = document.createElement("canvas");
        canvas.width = 20; canvas.height = 48;
        const ctx = canvas.getContext("2d");
        ctx.drawImage(image, 0, 0);
        image.close();
        const rejected = [];
        for (const starts of [[-1, 0], [0.5, 0], [13, 0], [0]]) {
            try { await render(sheet + sheet, "rgba", 20, 48, args[2], starts); }
            catch (error) { rejected.push(error.message); }
        }
        return {
            rejected,
            observations: [rgba, ctx.getImageData(0, 0, 20, 48).data].map(pixels => [
                pixels.slice(0, 6 * 20 * 4).every(c => c === 255),
                ...[6, 10, 24].map(y => Array.from(pixels.slice(y * 80, y * 80 + 4)))
            ])
        };
    });
    assert.equal(result.rejected.length, 4);
    for (const sample of result.observations)
        assert.deepEqual(sample, [true, [0, 0, 0, 255], [255, 0, 0, 255], [255, 0, 0, 255]]);
});

test("拒绝外部图片、活动内容、异常画布及不匹配的纸张尺寸，解析阶段不请求外部资源", async () => {
    const result = await page.evaluate(async () => {
        const blocked = [];
        const html = '<section class="report-page" style="width:10px;height:10px">';
        for (const child of [
            '<img src="https://example.invalid/pixel.png">',
            '<div style="background:url(https://example.invalid/background)"></div>',
            '<svg onload="window.executed=1"></svg>',
            '<script>window.executed=1</script>',
            '<iframe src="https://example.invalid/frame"></iframe>',
            '<img src="data:image/svg+xml;base64,PHN2Zy8+">',
            '<img src="data:image/png;base64,AQID">',
        ]) {
            try { await window.artsReportRaster.export(html + child + '</section>', "png", 10, 22); }
            catch (error) { blocked.push(error.message); }
        }
        for (const [format, w, h] of [["png", 11, 22], ["svg", 10, 22], ["bmp", 32768, 22], ["webp", 20000, 20000]]) {
            try { await window.artsReportRaster.export(html + '</section>', format, w, h); }
            catch (error) { blocked.push(error.message); }
        }
        return { blocked, executed: !!window.executed };
    });
    assert.equal(result.blocked.length, 11);
    assert.equal(result.executed, false);
    assert.deepEqual(requests, []);
});
