"use strict";

const path = require("node:path");
const fs = require("node:fs");
const koffi = require("koffi");
const { NativeCallError } = require("./index");

const AR_AOT = 1, AR_JIT = 2, AR_SCRIPTS = 4, AR_DESKTOP = 8;
const AR_PREVIEW = 1, AR_DESIGN = 2;
const AR_DESIGN_SAMPLE = 1, AR_TRUSTED_SCRIPT = 2, AR_REUSE_TRUSTED_HOST = 4;
const AR_PDF = 1, AR_HTML = 2;

// 进程内固定一个运行时，保留 Koffi 库和函数，禁止卸载 Native AOT。
let binding;
function load(directory) {
  const name = process.platform === "win32" ? "ArtsReport.Runtime.dll" :
    process.platform === "darwin" ? "libArtsReport.Runtime.dylib" : "libArtsReport.Runtime.so";
  const file = path.resolve(directory, name);
  if (binding) {
    if (binding.file !== file) throw new Error("同一进程不能切换 ArtsReport 运行时。");
    return binding;
  }
  const lib = koffi.load(file);
  const convention = process.platform === "win32" && process.arch === "ia32" ? "__stdcall " : "";
  const bind = signature => lib.func("int " + convention + signature);
  const api = {
    lib, file, graphics: [],
    capabilities: bind("ar_capabilities(void)"),
    lastError: bind("ar_last_error(void *buffer, int capacity)"),
    executeScript: bind("ar_execute_script(const char *script, void *buffer, int capacity)"),
    dialog: bind("ar_dialog(void *owner, int mode, const char *path, const char *items, int flags)"),
    create: bind("ar_create(_Out_ intptr_t *report)"),
    load: bind("ar_load(intptr_t report, const char *path)"),
    registerData: bind("ar_register_data(intptr_t report, const char *name, const char *rows)"),
    setParameter: bind("ar_set_parameter(intptr_t report, const char *name, const char *value)"),
    setHostKey: bind("ar_set_host_key(intptr_t report, const char *scope)"),
    prepare: bind("ar_prepare(intptr_t report, int flags)"),
    showDialog: bind("ar_show_dialog(intptr_t report, void *owner, int mode, int flags)"),
    exportPrepared: bind("ar_export_prepared(intptr_t report, const char *path, int format)"),
    print: bind("ar_print(intptr_t report, const char *printer, int copies)"),
    destroy: bind("ar_destroy(intptr_t report)"),
  };
  // node.exe 通常不在部署目录。按绝对路径预加载 AOT 同版图形库，避免修改 PATH。
  if (process.platform === "win32" && (api.capabilities() & AR_AOT)) {
    for (const name of ["libHarfBuzzSharp.dll", "libSkiaSharp.dll"]) {
      const component = path.resolve(directory, name);
      if (fs.existsSync(component)) api.graphics.push(koffi.load(component));
    }
  }
  binding = api;
  return binding;
}

function text(value) {
  if (value !== null && (typeof value !== "string" || value.includes("\0"))) {
    throw new TypeError("参数应为不含零字符的文本。");
  }
  return value;
}

function ownerPointer(owner) {
  if (typeof owner === "number" && !Number.isSafeInteger(owner)) throw new TypeError("窗口句柄无效。");
  return owner ? BigInt(owner) : null;
}

function decode(buffer) {
  const end = buffer.indexOf(0);
  if (end === -1) throw new Error("运行时输出缺少结束符。");
  return buffer.toString("utf8", 0, end);
}

class Runtime {
  #api;
  constructor(directory = process.env.ARTSREPORT_RUNTIME_DIR || ".") {
    this.#api = load(directory);
  }

  capabilities() {
    const flags = this.#api.capabilities();
    if (flags <= 0) throw new NativeCallError(flags, this.lastError() || "无法获取运行时能力。");
    return flags;
  }

  lastError() {
    for (const size of [4096, 65536, 1048576]) {
      const buffer = Buffer.alloc(size);
      const code = this.#api.lastError(buffer, size);
      if (code === 0) return decode(buffer);
      if (code !== 3) break;
    }
    return "";
  }

  #check(code) {
    if (code) throw new NativeCallError(code, this.lastError() || "ArtsReport 错误码 " + code);
  }

  // 只传入可信 C#。即使缓冲区不足也不会再次执行。
  executeScript(source, capacity = 65536) {
    if (!Number.isInteger(capacity) || capacity < 1 || capacity > 0x7fffffff) {
      throw new RangeError("缓冲区大小超出范围。");
    }
    const buffer = Buffer.alloc(capacity);
    this.#check(this.#api.executeScript(text(source), buffer, buffer.length));
    return decode(buffer);
  }

  dialog(mode, template, itemsJson = null, owner = 0, flags = 0) {
    this.#check(this.#api.dialog(ownerPointer(owner), mode, text(path.resolve(template)), text(itemsJson), flags));
  }

  create() {
    const handle = [null];
    this.#check(this.#api.create(handle));
    return new Report(this.#api, handle[0], code => this.#check(code));
  }
}

// 独占报表句柄，业务代码应在 finally 中 close()。
class Report {
  #api;
  #handle;
  #check;
  constructor(api, handle, check) {
    this.#api = api;
    this.#handle = handle;
    this.#check = check;
  }

  #call(operation, ...args) {
    if (this.#handle === null) throw new Error("报表已关闭。");
    this.#check(operation(this.#handle, ...args));
  }

  load(template) { this.#call(this.#api.load, text(path.resolve(template))); }
  registerData(name, rowsJson) { this.#call(this.#api.registerData, text(name), text(rowsJson)); }
  setParameter(name, value) { this.#call(this.#api.setParameter, text(name), text(value)); }
  setHostKey(scope) { this.#call(this.#api.setHostKey, text(scope)); }
  prepare(flags = 0) { this.#call(this.#api.prepare, flags); }
  showDialog(mode, owner = 0, flags = 0) {
    this.#call(this.#api.showDialog, ownerPointer(owner), mode, flags);
  }
  exportPrepared(file, format) {
    this.#call(this.#api.exportPrepared, text(path.resolve(file)), format);
  }
  print(printer = null, copies = 1) {
    if (!Number.isInteger(copies) || copies < 1 || copies > 999) {
      throw new RangeError("打印份数范围为 1 至 999。");
    }
    this.#call(this.#api.print, text(printer), copies);
  }
  close() {
    if (this.#handle !== null) {
      this.#call(this.#api.destroy);
      this.#handle = null;
    }
  }
}

module.exports = {
  Runtime, NativeCallError, AR_AOT, AR_JIT, AR_SCRIPTS, AR_DESKTOP, AR_PREVIEW, AR_DESIGN,
  AR_DESIGN_SAMPLE, AR_TRUSTED_SCRIPT, AR_REUSE_TRUSTED_HOST, AR_PDF, AR_HTML,
};
