# Node.js SDK

Node.js SDK 使用 `koffi` 调用 Native C ABI。安装依赖后，可以加载发布出的动态库并调用打印、HTML 预览和 PDF 导出能力。

## 安装依赖

```bash
cd sdk/node
npm install
```

## 进程内 AOT 与 JIT

使用 `artsreport-native/runtime` 子路径，设置 `ARTSREPORT_RUNTIME_DIR` 指向可信的运行时目录，默认读取当前目录。一个进程只加载一套实现。

```javascript
const { Runtime, AR_HTML } = require("artsreport-native/runtime");
const runtime = new Runtime();
const report = runtime.create();
try {
  report.load("hello.artsreport.json");
  report.setParameter("Caption", "销售清单 · Node.js");
  report.registerData("Items", JSON.stringify([{ Name: "笔", Quantity: 2, Amount: 12 }]));
  report.prepare();
  report.exportPrepared("sales.html", AR_HTML);
} finally {
  report.close();
}
```

`Runtime` 提供 `capabilities`、`lastError`、`dialog`、`executeScript` 和 `create`。报表还可调用 `showDialog`、`setHostKey` 和 `print`。窗口在调用线程同步显示，有主窗口时传入它的句柄。脚本只接受可信代码，不会因输出缓冲区不足自动重放。[示例与部署说明](../../demo/Native/Node/README.md)

## 原有 fa_* 示例

```javascript
const { ArtsReportNativeClient } = require("artsreport-native");

const client = new ArtsReportNativeClient("ArtsReportPrint.dll");
console.log(client.getPrintersJson());

client.renderPreviewHtml(template, dataJson, "preview.html", {
  templateFileName: "invoice.artsreport.json",
  dataSourceName: "Items",
});
client.exportPdf(template, dataJson, "preview.pdf", {
  templateFileName: "invoice.artsreport.json",
  dataSourceName: "Items",
});
```

错误会抛出 `NativeCallError`，其中 `resultCode` 保存 Native 返回码。
