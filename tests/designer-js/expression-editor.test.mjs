import assert from "node:assert/strict";
import fs from "node:fs";
import test from "node:test";
import vm from "node:vm";

test("表达式插入读取真实选区，恢复焦点不滚动画布", () => {
    const context = { window: {}, Map, Set, Array };
    vm.runInNewContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8"), context);
    const calls = [];
    const input = {
        selectionStart: 4, selectionEnd: 7,
        focus: options => calls.push(options.preventScroll),
        setSelectionRange: (start, end) => calls.push([start, end])
    };
    const api = context.window.artsReportDesigner;
    assert.deepEqual(Array.from(api.expressionSelection(input)), [4, 7]);
    api.focusExpression(input, 19);
    assert.deepEqual(calls, [true, [19, 19]]);
});
