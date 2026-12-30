const koffi = require("koffi");
const libraries = new Map();

const FA_SUCCESS = 0;
const FA_BUFFER_TOO_SMALL = 3;

class NativeCallError extends Error {
  constructor(resultCode, message) {
    super(message);
    this.name = "NativeCallError";
    this.resultCode = resultCode;
  }
}

class ArtsReportNativeClient {
  constructor(libraryPath) {
    const file = libraryPath || defaultLibraryName();
    if (!libraries.has(file)) libraries.set(file, koffi.load(file));
    const lib = libraries.get(file);
    this.library = {
      fa_get_printers: lib.func("int fa_get_printers(void *buffer, int size)"),
      fa_print_pdf: lib.func("int fa_print_pdf(const char *path, const char *printer, const char *options)"),
      fa_render_preview_html: lib.func("int fa_render_preview_html(const char *templateText, const char *rows, const char *path, const char *options)"),
      fa_export_pdf: lib.func("int fa_export_pdf(const char *templateText, const char *rows, const char *path, const char *options)"),
      fa_last_error: lib.func("int fa_last_error(void *buffer, int size)"),
    };
  }

  getPrintersJson() {
    return this.#readWithBuffer((buffer, size) => this.library.fa_get_printers(buffer, size));
  }

  printPdf(pdfPath, printerName = null, options = null) {
    const result = this.library.fa_print_pdf(pdfPath, printerName, optionsToJson(options));
    this.#throwIfFailed(result);
  }

  renderPreviewHtml(templateContent, dataJson, outputHtmlPath, options = null) {
    const result = this.library.fa_render_preview_html(
      templateContent,
      dataJson,
      outputHtmlPath,
      optionsToJson(options)
    );
    this.#throwIfFailed(result);
  }

  exportPdf(templateContent, dataJson, outputPdfPath, options = null) {
    const result = this.library.fa_export_pdf(
      templateContent,
      dataJson,
      outputPdfPath,
      optionsToJson(options)
    );
    this.#throwIfFailed(result);
  }

  lastError() {
    return this.#readWithBuffer((buffer, size) => this.library.fa_last_error(buffer, size));
  }

  #readWithBuffer(action) {
    let size = 4096;
    for (let attempt = 0; attempt < 4; attempt += 1) {
      const buffer = Buffer.alloc(size);
      const result = action(buffer, size);
      if (result === FA_SUCCESS) {
        return buffer.toString("utf8", 0, buffer.indexOf(0));
      }
      if (result !== FA_BUFFER_TOO_SMALL) {
        this.#throwIfFailed(result);
      }
      size *= 2;
    }
    this.#throwIfFailed(FA_BUFFER_TOO_SMALL);
    return "";
  }

  #throwIfFailed(result) {
    if (result === FA_SUCCESS) {
      return;
    }
    const message = this.lastError() || `Native 调用失败，错误码：${result}。`;
    throw new NativeCallError(result, message);
  }
}

function defaultLibraryName() {
  if (process.platform === "win32") {
    return "ArtsReportPrint.dll";
  }
  if (process.platform === "darwin") {
    return "libArtsReportPrint.dylib";
  }
  return "libArtsReportPrint.so";
}

function optionsToJson(options) {
  if (options === null || options === undefined) {
    return null;
  }
  return typeof options === "string" ? options : JSON.stringify(options);
}

module.exports = {
  ArtsReportNativeClient,
  NativeCallError,
  FA_SUCCESS,
  FA_BUFFER_TOO_SMALL,
};
