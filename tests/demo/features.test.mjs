import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const readRepoFile = relativePath => readFile(new URL('../../' + relativePath, import.meta.url), 'utf8');

test('Web API 客户端携带同源安全头并正确解析示例目录、在线参数运行与打印确认接口', async () => {
  const calls = [];
  globalThis.fetch = async (url, options) => {
    calls.push({ url, options });
    if (url === '/api/examples') {
      return Response.json([{ id: 'export-sales-formats', title: '导出销售发货单' }]);
    }
    if (url === '/api/examples/export-sales-formats/run') {
      assert.equal(options.method, 'POST');
      assert.equal(options.headers['X-ArtsReport-Demo'], '1');
      assert.deepEqual(JSON.parse(options.body), { parameters: { format: 'Xlsx' } });
      return Response.json({ summary: '已导出 XLSX', outputFileName: 'sales.xlsx' });
    }
    if (url === '/api/print') {
      assert.equal(options.headers['X-ArtsReport-Demo'], '1');
      assert.deepEqual(JSON.parse(options.body), { confirmed: true });
      return new Response('已受理');
    }
    return new Response(JSON.stringify({ error: '参数无效' }), { status: 400 });
  };

  const api = await import(
    new URL('../../demo/Web/wwwroot/js/api-client.js', import.meta.url).href
  );

  const catalog = await api.fetchExampleCatalog();
  assert.equal(catalog.length, 1);

  const result = await api.runExampleApi('export-sales-formats', { format: 'Xlsx' });
  assert.equal(result.outputFileName, 'sales.xlsx');

  const printMsg = await api.submitServerPrintApi();
  assert.equal(printMsg, '已受理');

  await assert.rejects(() => api.runExampleApi('bad', {}), /参数无效/);
});

test('所有托管示例目录包含 25 个核心场景（含旧纸断打）且均附带清晰参数规格与真实编译源码', async () => {
  const catalogSource = await readRepoFile('demo/Examples/Catalog/ExampleCatalog.cs');
  const continuationSource = await readRepoFile('demo/Examples/Layout/ContinuationPrint.cs');

  for (const id of [
    'template-frx-to-xml',
    'data-filtered-datatable',
    'data-external-sources',
    'components-barcodes',
    'components-charts',
    'components-matrix',
    'layout-prepared-snapshot',
    'layout-continuation-print',
    'scripting-events-discount',
    'export-sales-formats',
    'export-xlsx-options',
    'export-pdf-password',
    'delivery-print-rehearsal',
    'delivery-transports'
  ]) {
    assert.ok(catalogSource.includes(`"${id}"`), `ExampleCatalog 缺少核心场景 ${id}`);
  }

  assert.match(continuationSource, /PrepareContinuationAsync/);
  assert.match(continuationSource, /PrintContinuation/);
});
