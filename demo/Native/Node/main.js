"use strict";

const fs = require("node:fs");
const path = require("node:path");
const sdk = process.env.ARTSREPORT_SDK_DIR || path.join(__dirname, "../../../sdk");
const { Runtime, AR_PREVIEW, AR_DESIGN, AR_DESIGN_SAMPLE, AR_PDF, AR_HTML } =
  require(path.resolve(sdk, "node/runtime.js"));

function main(args) {
  const [action = "pdf"] = args;
  if (args.length > 1 || !["pdf", "html", "preview", "design", "script", "print"].includes(action)) {
    throw new Error("用法 node main.js [pdf|html|preview|design|script|print]");
  }
  const runtime = new Runtime();
  if (action === "script") {
    console.log(runtime.executeScript("return 6*7;"));
    return;
  }

  const report = runtime.create();
  try {
    report.load("hello.artsreport.json");
    report.setParameter("Caption", "销售清单 · Node.js");
    report.registerData("Items", fs.readFileSync("items.json", "utf8").replace(/^\uFEFF/, ""));
    if (action === "preview") {
      report.showDialog(AR_PREVIEW, 0);
    } else if (action === "design") {
      report.showDialog(AR_DESIGN, 0, AR_DESIGN_SAMPLE);
    } else if (action === "print") {
      report.print(); // 仅显式传入 print 才提交一份。
    } else {
      const output = "sales-node." + action;
      report.prepare();
      report.exportPrepared(output, action === "pdf" ? AR_PDF : AR_HTML);
      console.log(output);
    }
  } finally {
    report.close();
  }
}

try {
  main(process.argv.slice(2));
} catch (error) {
  console.error(error.message);
  process.exitCode = 1;
}
