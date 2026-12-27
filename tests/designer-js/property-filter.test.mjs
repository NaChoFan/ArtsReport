import assert from "node:assert/strict";
import fs from "node:fs";
import test from "node:test";
import vm from "node:vm";

function element(tagName, textContent, classNames = [], open = false) {
    return {
        tagName,
        textContent,
        classList: { contains: name => classNames.includes(name) },
        dataset: {},
        hidden: false,
        open,
    };
}

for (const [title, initialOpen] of [["自适应与保护", false], ["样式与条件格式", false], ["字体、边框与填充", true]]) {
    test(`移动鼠标引发属性面板重新过滤后保留手动状态：${title}`, () => {
        const context = vm.createContext({ window: {} });
        vm.runInContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8"), context);
        const section = element("DETAILS", title, [], initialOpen);
        const host = { children: [section], querySelector: () => null };
        const filter = context.window.artsReportDesigner.filterPropertyInspector;
        filter(host, "", "all");
        section.open = !initialOpen;
        filter(host, "", "all");
        assert.equal(section.open, !initialOpen);
    });
}

test("搜索期间手动折叠可保持，搜索结束恢复进入搜索前的选择", () => {
    const context = vm.createContext({ window: {} });
    vm.runInContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8"), context);
    const section = element("DETAILS", "字体、边框与填充");
    section.dataset.propertyCategory = "appearance";
    const host = { children: [section], querySelector: () => null };
    const filter = context.window.artsReportDesigner.filterPropertyInspector;
    filter(host, "", "all");
    section.open = true;
    filter(host, "字体", "all");
    section.open = false;
    filter(host, "字体", "all");
    assert.equal(section.open, false);
    filter(host, "", "layout");
    assert.equal(section.hidden, true);
    assert.equal(section.open, true);
    filter(host, "", "appearance");
    assert.equal(section.open, true);
    section.open = false;
    filter(host, "填充", "all");
    assert.equal(section.open, true);
    filter(host, "", "all");
    assert.equal(section.open, false);
});

test("属性搜索过滤顶级字段并恢复 details 的原始状态", () => {
    const context = { window: {}, Map, Set, Array };
    vm.createContext(context);
    vm.runInContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8"), context);

    const heading = element("H2", "属性");
    const filter = element("LABEL", "查找属性", ["property-filter"]);
    const empty = element("P", "当前对象没有匹配属性", ["property-filter-empty"]);
    const name = element("LABEL", "名称");
    const height = element("LABEL", "高度");
    const dataSource = element("LABEL", "数据源");
    const script = element("SECTION", "脚本事件 BeforePrint", ["script-editor"]);
    const appearance = element("DETAILS", "对象外观 字体 字号", [], false);
    const host = {
        children: [heading, filter, empty, name, height, dataSource, appearance, script],
        querySelector: selector => selector === ":scope > .property-filter-empty" ? empty : null,
    };

    context.window.artsReportDesigner.filterPropertyInspector(host, "字体");
    assert.equal(name.hidden, true);
    assert.equal(height.hidden, true);
    assert.equal(appearance.hidden, false);
    assert.equal(appearance.open, true);
    assert.equal(empty.hidden, true);

    context.window.artsReportDesigner.filterPropertyInspector(host, "", "layout");
    assert.equal(height.hidden, false);
    assert.equal(name.hidden, true);
    assert.equal(dataSource.hidden, true);
    assert.equal(appearance.hidden, true);

    context.window.artsReportDesigner.filterPropertyInspector(host, "", "script");
    assert.equal(script.hidden, false);
    assert.equal(height.hidden, true);

    context.window.artsReportDesigner.filterPropertyInspector(host, "数据", "data");
    assert.equal(dataSource.hidden, false);
    assert.equal(script.hidden, true);

    context.window.artsReportDesigner.filterPropertyInspector(host, "不存在", "all");
    assert.equal(empty.hidden, false);

    context.window.artsReportDesigner.filterPropertyInspector(host, "");
    assert.equal(name.hidden, false);
    assert.equal(height.hidden, false);
    assert.equal(appearance.hidden, false);
    assert.equal(appearance.open, false);
    assert.equal(empty.hidden, true);
});

test("搜索命中嵌套折叠面板时自动展开，清空搜索后恢复原折叠状态", () => {
    const context = vm.createContext({ window: {} });
    vm.runInContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8"), context);

    const nestedNumber = element("DETAILS", "数字 / 货币 / 百分比", [], false);
    const nestedDate = element("DETAILS", "日期 / 时间 / 布尔 / 自定义", [], false);
    const formatSection = element("DETAILS", "数据显示格式 数字 / 货币 / 百分比 日期 / 时间 / 布尔 / 自定义", [], false);
    formatSection.querySelectorAll = selector => selector === "details" ? [nestedNumber, nestedDate] : [];
    const host = { children: [formatSection], querySelector: () => null };
    const filter = context.window.artsReportDesigner.filterPropertyInspector;

    filter(host, "货币", "all");
    assert.equal(formatSection.open, true);
    assert.equal(nestedNumber.open, true);
    assert.equal(nestedDate.open, false);

    filter(host, "", "all");
    assert.equal(formatSection.open, false);
    assert.equal(nestedNumber.open, false);
    assert.equal(nestedDate.open, false);
});
