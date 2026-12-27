import assert from "node:assert/strict";
import fs from "node:fs";
import test from "node:test";

test("画布视觉与单格样式接入视口比例，Matrix不使用固定8px遮蔽模板字体", () => {
    const canvas = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/Components/ReportCanvas.razor", "utf8");
    const css = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/css/app.css", "utf8");
    assert.ok(canvas.includes("BuildBaseStyle(component, State.Report.Styles, State.Viewport.ZoomPercent / 100)"));
    assert.ok(canvas.includes("BuildTableCellStyle(cell, State.Viewport.ZoomPercent / 100, vectorBorders: true)"));
    const matrixStyle = css.match(/\.designer-matrix-preview\s*\{([^}]+)\}/)?.[1];
    assert.ok(matrixStyle); assert.match(matrixStyle, /font:inherit/); assert.doesNotMatch(matrixStyle, /font-size:\s*8px/);
});

test("窄数据带给名称保留空间，完整绑定仍可通过标题和无障碍名称查看", () => {
    const canvas = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/Components/ReportCanvas.razor", "utf8");
    const css = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/css/classic-designer.css", "utf8");
    assert.match(css, /\.compact-band\s*>\s*\.band-title\s+\.band-row-source\s*\{[^}]*max-width:\s*[1-9]\d%/);
    assert.ok(canvas.includes('aria-label="选择 Band @bandCaption"'));
    assert.ok(canvas.includes('title="选择 @bandCaption'));
});

test("经典工作区样式保持定位契约与固定底栏", () => {
    const css = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/css/classic-designer.css", "utf8");
    const index = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/index.html", "utf8");
    assert.equal((css.match(/\{/g) || []).length, (css.match(/\}/g) || []).length);
    // 校验资源与入口构建一致，而不是把历史版本写死在主题测试中。
    const build = index.match(/name="artsreport-designer-build" content="([^"]+)"/)?.[1];
    assert.ok(build);
    assert.ok(index.includes(`classic-designer.css?v=${build}`));
    assert.ok(index.includes(`app.css?v=${build}`));
    assert.ok(index.includes(`designer.js?v=${build}`));
    assert.ok(index.includes(`template-files.js?v=${build}`));
    assert.ok(index.includes(`text-measurement.js?v=${build}`));
    assert.ok(index.includes(`raster-export.js?v=${build}`));
    // 不覆盖移动命中层；纸张加装饰轨道的总宽度必须使用 border-box，标尺才与纸张原点一致。
    assert.doesNotMatch(css, /\.component-box\s*\{[^}]*position:/s);
    assert.match(css, /\.ruler-stage\s*\{[^}]*box-sizing:\s*border-box/s);
    assert.match(css, /\.canvas-status > \*\s*\{[^}]*white-space:\s*nowrap/s);
    assert.match(css, /\.canvas-workbench\s*\{[^}]*minmax\(0, 1fr\)/s);
});

test("画布样式大括号平衡且组件使用绝对定位", () => {
    const css = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/css/app.css", "utf8");
    const openingBraces = (css.match(/\{/g) || []).length;
    const closingBraces = (css.match(/\}/g) || []).length;

    // 多余的结束括号会让浏览器忽略后续 component-box 规则，表现为属性坐标变化但控件视觉不移动。
    assert.equal(closingBraces, openingBraces);
    assert.match(css, /\.component-box\s*\{[^}]*position:\s*absolute;/s);
    assert.match(css, /\.component-visual\s*\{[^}]*position:\s*absolute;[^}]*inset:\s*0;/s);
});

test("表格单元格显式接入组件 Pointer 移动主链", () => {
    const css = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/css/app.css", "utf8");
    const canvas = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/Components/ReportCanvas.razor", "utf8");
    const tableCellLine = canvas.split(/\r?\n/).find(line => line.includes('<td class="@GetTableCellSelectionClass')) || "";

    // 表格单元格需要保留单击选择与双击编辑，所以不能把命中全部交给外框；这里锁定其显式移动入口。
    assert.match(css, /\.designer-table-preview td\s*\{[^}]*cursor:\s*move;[^}]*user-select:\s*none;/s);
    assert.ok(tableCellLine.includes('@onpointerdown:stopPropagation="true"'));
    assert.ok(tableCellLine.includes('@onpointerdown:preventDefault="true"'));
    assert.ok(tableCellLine.includes('HandleComponentPointerDownAsync(table, band, eventArgs)'));
});

test("交叉表可编辑区域显式接入组件 Pointer 移动主链", () => {
    const css = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/css/app.css", "utf8");
    const canvas = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/Components/ReportCanvas.razor", "utf8");
    const matrixPointerLines = canvas
        .split(/\r?\n/)
        .filter(line => line.includes("HandleComponentPointerDownAsync(matrix, band, eventArgs)"));

    // 五个可编辑区域既要支持拖动整个交叉表，也要保留双击进入输入框的能力。
    assert.match(css, /\.designer-matrix-preview > \[title\]\s*\{[^}]*cursor:\s*move;[^}]*user-select:\s*none;/s);
    assert.equal(matrixPointerLines.length, 5);
    for (const line of matrixPointerLines) {
        assert.ok(line.includes('@onpointerdown:stopPropagation="true"'));
        assert.ok(line.includes('@onpointerdown:preventDefault="true"'));
        assert.ok(line.includes("@ondblclick"));
    }
});

test("Pointer 操作后画布保留撤销与重做快捷键", () => {
    const canvas = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/Components/ReportCanvas.razor", "utf8");

    assert.match(canvas, /focusElement.*_canvasHost/s);
    assert.match(canvas, /eventArgs\.CtrlKey.*eventArgs\.Key, "z".*State\.UndoAsync\(\)/s);
    assert.match(canvas, /eventArgs\.ShiftKey.*State\.RedoAsync\(\)/s);
    assert.match(canvas, /eventArgs\.Key, "y".*State\.RedoAsync\(\)/s);
});

test("画布原生 PointerMove 为窗口级跟踪提供可重复的拖动兜底", () => {
    const canvas = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/Components/ReportCanvas.razor", "utf8");

    // 桌面 WebView 若没有及时加载窗口跟踪脚本，Pointer Capture 仍应让画布自身完成移动和缩放。
    assert.match(canvas, /@onpointermove="@\(_capturedPointerId\.HasValue \? .*ContinueCanvasPointer\) : default\)"/);
    assert.match(canvas, /@onpointermove="@\(State\.HasPendingPaletteItem && !_capturedPointerId\.HasValue \? .*PreviewPaletteDrop\(band, e\)\) : default\)"/);
    assert.match(canvas, /private Task ContinueCanvasPointer\(PointerEventArgs eventArgs\)/);
    assert.match(canvas, /_capturedPointerId != eventArgs\.PointerId/);
    assert.match(canvas, /ContinuePointerOperation\(eventArgs\.ClientX, eventArgs\.ClientY, eventArgs\.PointerId\)/);
});

test("主选组件使用不裁剪的独立装饰层和显式拖动把手", () => {
    const css = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/css/app.css", "utf8");
    const canvas = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/Components/ReportCanvas.razor", "utf8");

    assert.match(canvas, /class="component-selection-adorners"/);
    assert.match(canvas, /class="component-move-handle"/);
    assert.match(canvas, /BeginMoveAsync\(component, band, eventArgs\)/);
    assert.match(css, /\.component-selection-adorners\s*\{[^}]*overflow:\s*visible;[^}]*pointer-events:\s*none;/s);
    assert.match(css, /\.component-selection-adorners > \.resize-handle\s*\{[^}]*pointer-events:\s*auto;/s);
    assert.match(css, /\.component-move-handle\s*\{[^}]*pointer-events:\s*auto;[^}]*cursor:\s*grab;/s);
});

test("图片透明色在设计器中使用 Canvas 精确逐像素处理", () => {
    const canvas = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/Components/ReportCanvas.razor", "utf8");
    const script = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8");

    assert.match(canvas, /canvas class="designer-picture-preview designer-picture-color-key"/);
    assert.match(canvas, /renderPictureColorKeys/);
    assert.match(script, /renderPictureColorKeys:\s*function/);
    assert.match(script, /pixels\.data\[index \+ 3\] = 0/);
    assert.match(script, /createPattern\(keyed, "repeat"\)/);
});

test("报表带在左侧轨道和纸张底边均支持手动拖动调整高度", () => {
    const css = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/css/app.css", "utf8");
    const canvas = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/Components/ReportCanvas.razor", "utf8");
    const shell = fs.readFileSync("src/ArtsReport.Designer.WebAssembly/Components/DesignerShell.razor", "utf8");

    assert.match(canvas, /class="band-rail-resize-handle"/);
    assert.match(canvas, /class="band-resize-handle"/);
    assert.match(canvas, /BeginBandResizeAsync\(band, eventArgs\)/);
    assert.match(canvas, /ResizeBandHeightWithKeyboard\(band, eventArgs\)/);
    assert.match(canvas, /class="band-resize-hud"/);
    assert.match(css, /\.band-rail-resize-handle\s*\{[^}]*cursor:\s*ns-resize;[^}]*touch-action:\s*none;/s);
    assert.match(css, /\.band-resize-handle\s*\{[^}]*cursor:\s*ns-resize;[^}]*touch-action:\s*none;/s);
    assert.match(shell, /insert-component-ribbon/);
});
