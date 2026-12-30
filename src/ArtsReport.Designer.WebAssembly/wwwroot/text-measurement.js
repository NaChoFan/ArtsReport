(function () {
    "use strict";
    let context;
    const millimetersPerPixel = 25.4 / 96;

    // FontFace.family是CSS描述符，可带引号及转义；模板中的名称则是文字，不解析为CSS列表。
    function fontFaceFamily(value) {
        let family = value.trim();
        if ((family[0] === '"' && family.at(-1) === '"') || (family[0] === "'" && family.at(-1) === "'"))
            family = family.slice(1, -1);
        return family.replace(/\\(?:([0-9a-fA-F]{1,6})[ \t\r\n\f]?|([^\r\n\f]))/g, (_, hex, character) => {
            if (!hex) return character;
            const code = Number.parseInt(hex, 16);
            return String.fromCodePoint(code === 0 || code > 0x10ffff || (code >= 0xd800 && code <= 0xdfff) ? 0xfffd : code);
        }).toLowerCase();
    }

    // ready本身不报告下载失败；同时观察FontFace.load/loaded，并始终清理超时器。
    // 按字体族加载全部已注册变体及unicode-range片段，不依赖只含拉丁字的探针。
    async function prepare(timeoutMilliseconds = 15000, families = null) {
        if (!Number.isFinite(timeoutMilliseconds) || timeoutMilliseconds <= 0)
            throw new Error("字体等待超时必须为正有限毫秒数。");
        if (families !== null && (!Array.isArray(families) || families.some(family => typeof family !== "string" || !family.trim())))
            throw new Error("字体预加载要求非空字体族名称数组。");
        const fonts = document.fonts;
        if (!fonts) return;
        let timer;
        try {
            const requested = new Set((families ?? []).map(family => family.toLowerCase()));
            const loading = [];
            if (typeof fonts[Symbol.iterator] === "function") {
                for (const face of fonts) {
                    if (requested.size && requested.has(fontFaceFamily(face.family))) loading.push(face.load());
                    else if (face.status === "loading") loading.push(face.loaded);
                }
            }
            await Promise.race([
                Promise.all([fonts.ready, ...loading]),
                new Promise((_, reject) => { timer = setTimeout(() => reject(new Error("等待浏览器字体加载超时，请检查字体资源后重试。")), timeoutMilliseconds); })
            ]);
            if (fonts.status === "loading") throw new Error("浏览器字体仍在加载，请稍后重试。");
        } finally { clearTimeout(timer); }
    }

    // Canvas使用CSS像素，不能乘devicePixelRatio；仅创建离屏元素，不抢焦点或操作用户画布。
    function measure(text, style) {
        if (typeof text !== "string" || !style || !Number.isFinite(style.fontSize) || style.fontSize <= 0)
            throw new Error("字体测量要求有效文字和正有限字号。");
        if (document.fonts?.status === "loading")
            throw new Error("浏览器字体正在加载，请稍后重新预览。");
        const size = style.fontSize * (96 / 72);
        if (!Number.isFinite(size)) throw new Error("字体字号换算超出有限像素范围。");
        context ??= document.createElement("canvas").getContext("2d");
        if (!context) throw new Error("当前浏览器不支持Canvas文字测量。");
        const family = typeof style.fontFamily === "string" && style.fontFamily.trim() ? style.fontFamily : "Microsoft YaHei";
        // 重置再赋值，防止非法字体声明被浏览器忽略时沿用上一次组件的字体。
        context.font = "10px sans-serif";
        context.font = `${style.italic ? "italic " : ""}${style.bold ? "bold " : ""}${size}px ${JSON.stringify(family)}, sans-serif`;
        context.textBaseline = "alphabetic";
        context.textAlign = "left";
        const metrics = context.measureText(text);
        if (document.fonts?.status === "loading")
            throw new Error("测量触发了字体加载，请加载完成后重新预览。");
        const probe = Number.isFinite(metrics.fontBoundingBoxAscent) && Number.isFinite(metrics.fontBoundingBoxDescent)
            ? metrics : context.measureText("Mg");
        const fontAscent = Number.isFinite(probe.fontBoundingBoxAscent) ? probe.fontBoundingBoxAscent : probe.actualBoundingBoxAscent;
        const fontDescent = Number.isFinite(probe.fontBoundingBoxDescent) ? probe.fontBoundingBoxDescent : probe.actualBoundingBoxDescent;
        if (!Number.isFinite(metrics.width) || metrics.width < 0 || !Number.isFinite(fontAscent) || !Number.isFinite(fontDescent)
            || Math.max(0, fontAscent) + Math.max(0, fontDescent) <= 0)
            throw new Error("浏览器没有返回有效的字体宽度或垂直指标。");
        // fontBoundingBox仅代表首选字体；当前文字的实际包络可覆盖回退字形或组合字的更大墨迹。
        const ascent = Math.max(0, fontAscent, Number.isFinite(metrics.actualBoundingBoxAscent) ? metrics.actualBoundingBoxAscent : 0);
        const descent = Math.max(0, fontDescent, Number.isFinite(metrics.actualBoundingBoxDescent) ? metrics.actualBoundingBoxDescent : 0);
        const leading = Math.max(0, size - ascent - descent);
        return { width: metrics.width * millimetersPerPixel, ascent: ascent * millimetersPerPixel,
            descent: descent * millimetersPerPixel, leading: leading * millimetersPerPixel };
    }

    // 与设计器页面语言一致。保留重音差异，忽略大小写，数值转换由数据带比较器完成。
    const collator = new Intl.Collator(document.documentElement?.lang || undefined, { sensitivity: "accent" });
    window.artsReportText = Object.freeze({ measure, prepare, compare: collator.compare });
})();
