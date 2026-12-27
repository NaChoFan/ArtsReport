const fs = require("fs");
const path = require("path");
const { ArtsReportNativeClient, NativeCallError } = require("../index");

function main() {
  const root = findRepositoryRoot(__dirname);
  const libraryPath = process.argv[2] || undefined;
  const client = new ArtsReportNativeClient(libraryPath);

  const template = fs.readFileSync(path.join(root, "samples", "templates", "invoice.artsreport.json"), "utf8");
  const dataJson = fs.readFileSync(path.join(root, "samples", "data", "invoice-items.json"), "utf8");
  const outputDir = path.join(root, "artifacts", "sdk-node");
  fs.mkdirSync(outputDir, { recursive: true });

  const options = {
    templateFileName: "invoice.artsreport.json",
    dataSourceName: "Items",
  };

  console.log(client.getPrintersJson());
  client.renderPreviewHtml(template, dataJson, path.join(outputDir, "preview.html"), options);
  client.exportPdf(template, dataJson, path.join(outputDir, "preview.pdf"), options);
}

function findRepositoryRoot(startDirectory) {
  let directory = startDirectory;
  while (directory && directory !== path.dirname(directory)) {
    if (fs.existsSync(path.join(directory, "samples", "templates"))) {
      return directory;
    }
    directory = path.dirname(directory);
  }
  throw new Error("找不到仓库根目录，请从 ArtsReport 仓库内运行示例。");
}

try {
  main();
} catch (error) {
  if (error instanceof NativeCallError) {
    console.error(error.message);
    process.exit(error.resultCode);
  }
  throw error;
}
