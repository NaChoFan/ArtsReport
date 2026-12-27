(() => {
    "use strict";

    const gap = 12;
    const allowedTags = new Set((
        "section div span a img b strong i em u br p ul ol li table colgroup col tbody thead tr td th " +
        "svg g rect path line polygon polyline circle ellipse text tspan title desc"
    ).split(" "));
    const bitmapData = /^data:image\/(?:png|jpeg|jpg|webp|gif|bmp);base64,[a-z0-9+/]+={0,2}$/i;
    const tile = /url\(\s*["']?(data:image\/(?:png|jpeg|jpg|webp|gif|bmp);base64,[a-z0-9+/]+={0,2})["']?\s*\)/gi;

    function checkCss(css, images) {
        // 瓦片图片只能是内嵌位图。拒绝其余资源调用、转义及注释，不能借 CSS 再加载外部文件。
        const remaining = css.replace(tile, (_, url) => {
            images.add(url);
            return "";
        });
        if (/\\|\/\*|@(?!media\b)|(?:url|image|image-set|src|var)\s*\(/i.test(remaining)) {
            throw new Error("位图导出仅支持报表内嵌的样式和图片，请移除外部资源。");
        }
    }

    function checkPage(page, images) {
        // 模板文档从不挂载到业务页面。只保留 HTML 渲染器生成的静态结构和 SVG 绘图元素。
        for (const element of [page, ...page.querySelectorAll("*")]) {
            if (!allowedTags.has(element.localName)) throw new Error("报表包含位图导出不支持的活动内容。");
            for (const attribute of Array.from(element.attributes)) {
                const name = attribute.localName.toLowerCase();
                if (name === "href" && element.localName === "a") {
                    element.removeAttributeNode(attribute);
                } else if (name === "src" && element.localName === "img") {
                    if (!bitmapData.test(attribute.value)) throw new Error("位图导出不加载外部图片，请先嵌入 PNG 或 JPEG 等位图。");
                    images.add(attribute.value);
                } else if (/^(?:on.*|href|src|srcset|background|poster|is|base)$/.test(name)) {
                    throw new Error("报表包含位图导出不支持的事件或资源地址。");
                } else if (name === "style" || element.namespaceURI === "http://www.w3.org/2000/svg" &&
                    !["aria-label", "class", "id", "xmlns"].includes(name)) {
                    checkCss(attribute.value, images);
                }
            }
        }
    }

    function pixels(size, paperSizes, index) {
        if (!/^(?:\d+(?:\.\d+)?)px$/.test(size)) throw new Error("报表页面缺少有效的像素尺寸。");
        const css = parseFloat(size);
        if (paperSizes === undefined) return Math.max(1, Math.ceil(css));
        // CSS 序列化只保留三位小数。原始值刚超过整数时，以布局层按完整精度向上取整的结果为准。
        const exact = paperSizes[index];
        if (!Number.isSafeInteger(exact) || exact < 1 || Math.abs(exact - css) > 1) {
            throw new Error("报表纸张尺寸与页面样式不一致，请重新生成预览。");
        }
        return exact;
    }

    async function decode(url, error) {
        const image = new Image();
        image.src = url;
        try {
            await image.decode();
        } catch {
            throw new Error(error);
        }
        return image;
    }

    async function paintPage(context, paper, top, styles) {
        const { page, width, height } = paper;
        const images = new Set();
        checkPage(page, images);
        for (const url of images) await decode(url, "嵌入的位图无法解码，请检查图片格式。");

        // XMLSerializer 为 XHTML 及内部条码、图表 SVG 分别写入命名空间，避免嵌套矢量元素丢失。
        const markup = new XMLSerializer().serializeToString(page);
        const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="' + width + '" height="' + height + '">' +
            '<foreignObject width="100%" height="100%"><body xmlns="http://www.w3.org/1999/xhtml">' +
            styles + '<style>body{margin:0;background:white}.report-page{margin:0!important;box-shadow:none!important;' +
            'background:white;overflow:hidden}.report-band{border-bottom:none!important}</style>' +
            markup + '</body></foreignObject></svg>';
        const image = await decode("data:image/svg+xml;charset=utf-8," + encodeURIComponent(svg),
            "浏览器不能绘制报表页，请检查页面标记、数据图片权限或单页大小。");
        context.fillStyle = "#ffffff";
        context.fillRect(0, top, width, height);
        // 断打首张在最终画布上按完整像素截取。旧纸区域只保留白底，负坐标、粗描边及抗锯齿不能越界。
        const start = paper.start;
        if (start === 0) context.drawImage(image, 0, top);
        else if (start < height)
            context.drawImage(image, 0, start, width, height - start, 0, top + start, width, height - start);
    }

    async function encode(canvas, context, format) {
        if (format === "bmp" || format === "tiff" || format === "rgba") {
            // BMP 与 TIFF 容器及行方向由共享 C# 编码器统一处理；这里只返回从上至下的 RGBA。
            const rgba = context.getImageData(0, 0, canvas.width, canvas.height).data;
            return new Uint8Array(rgba.buffer, rgba.byteOffset, rgba.byteLength);
        }
        const type = "image/" + format;
        const blob = await new Promise(resolve => canvas.toBlob(resolve, type, format === "jpeg" ? 0.92 : 1));
        // 不支持的格式在部分浏览器会静默回落为 PNG，不能将回落内容交给其他扩展名。
        if (!blob || blob.type !== type) throw new Error("浏览器无法编码 " + format.toUpperCase() + "，请更换格式或缩小报表。");
        return new Uint8Array(await blob.arrayBuffer());
    }

    async function exportRaster(html, format, width, height, paperSizes, continuationStarts) {
        if (!["png", "jpeg", "webp", "bmp", "tiff", "rgba"].includes(format)) throw new Error("未知的报表位图格式。");
        if (![width, height].every(size => Number.isSafeInteger(size) && size > 0 && size <= 32767) ||
            width * height > 120000000) {
            throw new Error("报表尺寸超出浏览器画布上限，请缩小页面或减少一次导出的页数。");
        }

        // template 的内容属于独立的惰性文档，解析阶段不会执行脚本、加载图片或激活外部样式。
        const template = document.createElement("template");
        template.innerHTML = html;
        const serialize = new XMLSerializer();
        const styles = Array.from(template.content.querySelectorAll("style"), style => {
            checkCss(style.textContent, new Set());
            return serialize.serializeToString(style);
        }).join("");
        const sections = template.content.querySelectorAll("section.report-page");
        if (paperSizes !== undefined && (!(Array.isArray(paperSizes) || paperSizes instanceof Int32Array) ||
            paperSizes.length !== sections.length * 2)) {
            throw new Error("报表纸张尺寸列表与实际页数不一致。");
        }
        if (continuationStarts !== undefined && (!(Array.isArray(continuationStarts) || continuationStarts instanceof Int32Array) ||
            continuationStarts.length !== sections.length)) {
            throw new Error("断打起印位置与报表页数不一致。");
        }
        const pages = Array.from(sections, (page, index) => ({
            page,
            start: continuationStarts === undefined ? 0 : continuationStarts[index],
            width: pixels(page.style.width, paperSizes, index * 2),
            height: pixels(page.style.height, paperSizes, index * 2 + 1)
        }));
        if (pages.some(paper => !Number.isSafeInteger(paper.start) || paper.start < 0 || paper.start > paper.height)) {
            throw new Error("断打起印位置超出纸张范围。");
        }
        if (pages.reduce((w, page) => Math.max(w, page.width), 1) !== width ||
            Math.max(1, pages.reduce((h, page) => h + page.height + gap, 0)) !== height) {
            throw new Error("报表分页与目标位图尺寸不一致，请重新生成预览。");
        }

        const canvas = document.createElement("canvas");
        canvas.width = width;
        canvas.height = height;
        try {
            // 所有格式统一采用像素回读模式，避免同一条码在硬件及软件画布间切换时边缘灰度漂移。
            const context = canvas.getContext("2d", { alpha: false, willReadFrequently: true });
            if (!context) throw new Error("浏览器无法创建位图画布，请缩小报表后重试。");
            context.fillStyle = "#eef0f3";
            context.fillRect(0, 0, width, height);
            let top = 0;
            for (const paper of pages) {
                await paintPage(context, paper, top, styles);
                top += paper.height + gap;
            }
            return await encode(canvas, context, format);
        } catch (error) {
            if (error.name === "SecurityError") throw new Error("浏览器阻止跨源位图读取，请使用内嵌图片。");
            throw error;
        } finally {
            // 释放连续页面像素缓冲，不在重复导出时累积大画布。
            canvas.width = canvas.height = 0;
        }
    }

    window.artsReportRaster = { export: exportRaster };
})();
