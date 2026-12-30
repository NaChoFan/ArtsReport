// 仅把 FRX 码制名和纯文本交给本地编码器。模板不能传入绘制选项、脚本、SVG 或资源地址。
(() => {
    "use strict";

    const formats = new Map([
        ["2/5 Industrial", "industrial2of5"],
        ["2/5 Matrix", "matrix2of5"],
        ["Deutsche Identcode", "identcode"],
        ["Deutsche Leitcode", "leitcode"],
        ["MSI", "msi"],
        ["Plessey", "plessey"],
        ["PostNet", "postnet"],
        ["Intelligent Mail (USPS)", "onecode"],
        ["Japan Post 4 State Code", "japanpost"],
        ["MaxiCode", "maxicode"],
        ["Aztec", "azteccode"],
        ["Code128", "code128"],
        ["GS1 DataBar Omnidirectional", "databaromni"],
        ["GS1 DataBar Limited", "databarlimited"],
        ["GS1 DataBar Stacked Omnidirectional", "databarstackedomni"],
        ["GS1 DataBar Stacked", "databarstacked"],
        ["ITF-14", "itf14"],
        ["Code39 Extended", "code39ext"],
        ["Code93 Extended", "code93ext"]
    ]);

    // FRX 可指定未补位的 GTIN 或省略应用标识符。校验位由编码器计算或验证，不改模板值。
    function normalize(bcid, value) {
        if (bcid.startsWith("databar")) return value.startsWith("(01)") ? value : "(01)" + value;
        if (bcid === "itf14") return value.replaceAll(" ", "").padStart(13, "0");
        return value;
    }

    // 单独绘制人眼可读文字，避免不同码制的文本随条宽拉伸，堆叠码也能显示完整 GTIN。
    function caption(bcid, value, text) {
        if (bcid.startsWith("databar")) bcid = "databaromni";
        if (!["identcode", "leitcode", "itf14", "databaromni"].includes(bcid)) return value;
        const raw = window.bwipjs.raw({ bcid, text, includetext: true })[0];
        const label = raw.txt.map(segment => segment[0]).join("");
        return bcid === "itf14" ? label.replace(/^(\d)(\d{2})(\d{5})(\d{5})(\d)$/, "$1 $2 $3 $4 $5") : label;
    }

    // 旧版 PostNet 也允许直接打印非标准长度的数字序列。每个数字五条，两端各一个长条，不另加校验位。
    function drawPostalDigits(context, digits, width, height) {
        if (!/^\d+$/.test(digits)) throw new Error("PostNet 只允许数字。");
        const patterns = ["11000", "00011", "00101", "00110", "01001", "01010", "01100", "10001", "10010", "10100"];
        const bars = "1" + Array.from(digits, digit => patterns[Number(digit)]).join("") + "1";
        const step = width / (bars.length - 1 + 1 / 3);
        const thickness = Math.max(1, Math.round(step / 3));
        for (let i = 0; i < bars.length; i++) {
            const top = bars[i] === "1" ? 0 : Math.round(height * 0.6);
            context.fillRect(Math.round(i * step), top, thickness, height - top);
        }
    }

    function encode(bcid, text, matrix) {
        const source = document.createElement("canvas");
        const options = { bcid, text, scale: matrix ? 8 : text.length > 48 ? 3 : 6, includetext: false };
        if (bcid === "maxicode") options.mode = 4;
        if (bcid === "msi") options.includecheck = true;
        if (bcid === "azteccode") {
            options.eclevel = 33;
            // 短消息先尝试紧凑格式，超出容量时改用完整矩阵。
            try {
                return window.bwipjs.toCanvas(source, { ...options, format: "compact" });
            } catch {
                options.format = "full";
            }
        }
        return window.bwipjs.toCanvas(source, options);
    }

    // 按约 400 DPI 生成受限尺寸的离屏位图。预览和打印共同使用同一份 PNG。
    function render(kind, value, showText, widthMm, heightMm) {
        const bcid = formats.get(kind);
        if (!bcid) throw new Error("不支持的扩展条码类型。");
        const matrix = bcid === "azteccode" || bcid === "maxicode";
        if (typeof value !== "string" || !value.length || value.length > (matrix ? 2048 : 128))
            throw new Error("条码内容为空或超出允许长度。");
        if (![widthMm, heightMm].every(size => Number.isFinite(size) && size > 0))
            throw new Error("条码尺寸必须为正数。");

        const text = normalize(bcid, value);
        const pixelsPerMm = Math.min(16, 3072 / Math.max(widthMm, heightMm));
        const canvas = document.createElement("canvas");
        const width = canvas.width = Math.max(1, Math.round(widthMm * pixelsPerMm));
        const height = canvas.height = Math.max(1, Math.round(heightMm * pixelsPerMm));
        const context = canvas.getContext("2d");
        const label = showText === true ? caption(bcid, value, text) : "";
        const labelHeight = label ? Math.round(Math.min(height * 0.4, 4.5 * pixelsPerMm)) : 0;
        const barHeight = height - labelHeight;
        context.fillStyle = "#000";
        if (bcid === "postnet" && ![5, 9, 11].includes(text.length)) {
            drawPostalDigits(context, text, width, barHeight);
        } else {
            const source = encode(bcid, text, matrix);
            const scale = Math.min(width / source.width, barHeight / source.height);
            const w = matrix ? Math.round(source.width * scale) : width;
            const h = matrix ? Math.round(source.height * scale) : barHeight;
            context.imageSmoothingEnabled = false;
            context.drawImage(source, Math.round((width - w) / 2), Math.round((barHeight - h) / 2), w, h);
        }
        if (labelHeight) {
            context.font = Math.round(labelHeight * 0.8) + "px Arial, sans-serif";
            context.textAlign = "center";
            context.textBaseline = "middle";
            context.fillText(label, width / 2, barHeight + labelHeight / 2, width);
        }
        const png = canvas.toDataURL("image/png");
        if (!png.startsWith("data:image/png;base64,")) throw new Error("条码位图生成失败。");
        return png;
    }

    window.artsReportBarcode = Object.freeze({ render });
})();
