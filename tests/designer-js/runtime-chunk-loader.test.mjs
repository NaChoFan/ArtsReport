import assert from "node:assert/strict";
import fs from "node:fs";
import test from "node:test";
import vm from "node:vm";

test("桌面回环宿主按 Range 分段加载并拼接 dotnet.native.wasm", async () => {
    const runtime = new Uint8Array(300_000);
    for (let index = 0; index < runtime.length; index++) runtime[index] = index % 251;
    const requestedRanges = [];
    let startOptions;
    const document = { baseURI: "http://127.0.0.1:17860/", getElementById: () => null };
    const window = {
        document,
        location: { reload() {} },
        addEventListener() {},
        removeEventListener() {},
        setTimeout() { return 1; },
    };
    const fetch = async (_uri, options) => {
        const match = /^bytes=(\d+)-(\d+)$/.exec(options.headers.Range);
        assert.ok(match);
        const start = Number(match[1]);
        const end = Math.min(Number(match[2]), runtime.length - 1);
        requestedRanges.push(options.headers.Range);
        const body = runtime.slice(start, end + 1);
        return {
            status: 206,
            headers: { get: name => name === "Content-Range" ? `bytes ${start}-${end}/${runtime.length}` : null },
            arrayBuffer: async () => body.buffer,
        };
    };
    const Blazor = { start(options) { startOptions = options; return Promise.resolve(); } };
    const context = { window, document, fetch, Blazor, URL, Response, Uint8Array, Map, Set, Array, Number, Math, Promise, Error, String };
    vm.createContext(context);
    vm.runInContext(fs.readFileSync("src/ArtsReport.Designer.WebAssembly/wwwroot/designer.js", "utf8"), context);

    await window.artsReportStartBlazor();
    const response = await startOptions.loadBootResource(
        "dotnetwasm",
        "dotnet.native.wasm",
        "_framework/dotnet.native.wasm",
        "");
    const actual = new Uint8Array(await response.arrayBuffer());

    assert.deepEqual(actual, runtime);
    assert.equal(requestedRanges.length, 2);
    assert.equal(requestedRanges[0], "bytes=0-262143");
    assert.equal(requestedRanges[1], "bytes=262144-524287");
    assert.equal(response.headers.get("Content-Type"), "application/wasm");
    assert.equal(startOptions.loadBootResource("dotnetwasm", "dotnet.native.wasm", "https://example.com/runtime.wasm", ""), undefined);
});
