import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const read = path => readFileSync(new URL('../../demo/' + path, import.meta.url), 'utf8');

test('托管示例和集成测试统一使用同一版 ArtsReport 包，示例只从 NuGet.org 还原', () => {
  const version = '0.1.0-preview.10';
  const solution = read('ArtsReport.Demos.slnx');
  const projects = [...solution.matchAll(/<Project Path="([^"]+\.csproj)"/g)].map(m => m[1]);
  assert.ok(projects.length > 0);
  const samples = [
    '../samples/Examples/Demo.Smoke.csproj', '../samples/Warehouse/Demo.Warehouse.csproj',
    '../samples/integration/HostIntegrationSmoke.csproj', '../samples/DllReference/DllReference.csproj'
  ];
  const testProject = '../tests/Demo.Integration.Tests/Demo.Integration.Tests.csproj';
  for (const path of [...projects, ...samples, testProject, 'Directory.Build.props', 'Directory.Build.targets']) {
    const xml = read(path);
    // 集成测试引用 Web 示例，以便在进程内通过真实 HTTP 运行。
    const references = [...xml.matchAll(/<ProjectReference\b[^>]*\bInclude="([^"]+)"/g)].map(m => m[1]);
    assert.deepEqual(references, path === testProject ? ['../../demo/Web/Demo.Web.csproj'] : [], path);
    assert.doesNotMatch(xml, /<(?:Reference|HintPath|RestoreAdditionalProjectSources)\b|\.artifacts[\\/]|[\\/]src[\\/]|FunnyArts\.ArtsReport\./, path);
    if (!path.endsWith('.csproj')) continue;
    const packages = [...xml.matchAll(/<PackageReference\b[^>]*\bInclude="ArtsReport\.[^"]+"[^>]*>/g)];
    assert.ok(packages.length > 0, path);
    for (const [entry] of packages) assert.equal(entry.match(/\bVersion="([^"]+)"/)?.[1], version, path);
  }
  assert.ok(read('../samples/Warehouse/Views/MainWindow.xaml').includes(version), '仓储示例窗口版本');
  const config = read('NuGet.Config');
  assert.match(config, /<clear\s*\/>/);
  assert.deepEqual([...config.matchAll(/<add key="[^"]+" value="([^"]+)"/g)].map(m => m[1]),
    ['https://api.nuget.org/v3/index.json']);
});

// 只检查事件本身，避免同文件其他方法中的调用掩盖接线错误。测试不运行任何打印代码。
function handler(source, name) {
  const match = source.match(new RegExp('^([ \\t]*)(?:private (?:async )?)?void ' + name + '\\(.*?^\\1}', 'ms'));
  assert.ok(match, '缺少事件方法 ' + name);
  return match[0];
}

test('销售示例模板的明细带都绑定 Items，按字段接收业务数据', () => {
  for (const folder of ['WinForms', 'Wpf', 'Avalonia', 'Web/wwwroot', 'Cpp', 'QuickStart', 'Native']) {
    const template = JSON.parse(read(folder + '/hello.artsreport.json'));
    const items = template.dataSources.find(source => source.name === 'Items');
    assert.ok(items?.enabled && items.kind === 'Object', folder);
    assert.deepEqual(items.fields.map(field => field.name), ['Name', 'Quantity', 'Amount'], folder);
    assert.ok(template.pages.some(page => page.bands.some(band =>
      band.kind === 'Data' && band.dataSourceName === 'Items')), folder);
    if (['WinForms', 'Wpf', 'Avalonia'].includes(folder))
      assert.equal(items.referenceName, 'Sales.Items', folder);
  }
});

test('三个桌面示例随程序提供未绑定的空白数据带，字段来自数据集', () => {
  for (const platform of ['WinForms', 'Wpf', 'Avalonia']) {
    const template = JSON.parse(read(platform + '/blank.artsreport.json'));
    assert.equal(template.dataSources?.length ?? 0, 0, platform);
    assert.ok(template.pages.some(page => page.bands.some(band =>
      band.kind === 'Data' && !band.dataSourceName && !band.components?.length)), platform);
    assert.match(read(platform + '/Demo.' + platform + '.csproj'), /Update="blank\.artsreport\.json" CopyToOutputDirectory="PreserveNewest"/);
    const data = read(platform + '/Data/SalesData.cs');
    assert.match(data, /Columns\.Add\("UnitPrice", typeof\(decimal\)\)/);
    assert.doesNotMatch(data, /CanRegister|PreviewJson|JsonSerializer/);
  }
});

for (const [platform, view] of [
  ['WinForms', 'DemoForm'],
  ['SqlParameters', 'DemoForm'],
  ['Wpf', 'MainWindow.xaml'],
  ['Avalonia', 'MainWindow.axaml']
]) {
  test(platform + ' 五个按钮直接调用各自的事件和报表 API', () => {
    const path = platform + '/Views/' + view;
    const winForms = view === 'DemoForm';
    const layout = read(path + (winForms ? '.Designer.cs' : ''));
    const code = read(path + '.cs');
    function click(action) {
      const name = action + (winForms ? 'Button_Click' : '_Click');
      const button = action[0].toLowerCase() + action.slice(1) + 'Button';
      const binding = winForms ? button + '.Click += ' + name + ';' : 'Click="' + name + '"';
      assert.ok(layout.includes(binding), binding);
      return handler(code, name);
    }

    assert.match(click('SelectFile'), /OpenFileDialog|OpenFilePickerAsync/);
    if (platform === 'SqlParameters') {
      assert.match(click('Design'), /report\.LoadAsync\([\s\S]*report\.DesignAsync\(/);
    } else {
      assert.doesNotMatch(layout, /filePath\.ReadOnly\s*=\s*true|IsReadOnly="True"/);
      assert.doesNotMatch(code, /System\.Reflection|ReportDocumentFactory|\.Document\.Pages/);
      assert.match(click('Design'), /report\.LoadOrCreateAsync\([fF]ilePath\.Text!?\)[\s\S]*SalesData\.Create\(\)[\s\S]*report\.DesignAsync\(/);
    }
    assert.match(click('Preview'), /report\.LoadAsync\([\s\S]*report\.ShowAsync\(/);
    const print = click('Print');
    const silent = click('SilentPrint');
    if (platform === 'WinForms' || platform === 'Avalonia') {
      assert.match(print, /report\.DefaultPrinterName[\s\S]*ShowDialog/);
      assert.doesNotMatch(code, /#if\b/);
    }
    if (platform === 'Avalonia') {
      assert.match(silent, /options\.PrinterName \?\? report\.DefaultPrinterName/);
      assert.match(silent, /printer is null[\s\S]*"PDF"[\s\S]*"XPS"[\s\S]*return;[\s\S]*options\.PrinterName = printer\.Name/);
    }
    if (platform !== 'SqlParameters') {
      assert.doesNotMatch(code, /SetDesignerPreviewDataAsync|SalesData\.CanRegister|SalesData\.PreviewJson/);
      for (const action of ['Design', 'Preview', 'Print', 'SilentPrint']) {
        const body = click(action);
        const setup = body.split(/report\.(?:DesignAsync|ShowAsync|PrintAsync|Print)\(/)[0];
        if (action === 'Design') {
          assert.match(setup, /report\.RegisterData\(data, "Sales", enableAllTables: true\)/);
          assert.doesNotMatch(setup, /\bif\s*\(|\.DataSources\b/);
        } else {
          assert.match(setup, /report\.Load(?:Async)?\([\s\S]*SalesData\.Create\(\)/, action);
          assert.doesNotMatch(body, /LoadOrCreateAsync/);
          assert.match(setup, /report\.RegisterData\(data, "Sales"\)/, action);
        }
      }
    }
    if (platform === 'Wpf') {
      assert.match(print, /ShowDialog = true;[\s\S]*report\.Print\(/);
      assert.match(silent, /ShowDialog = false;[\s\S]*report\.Print\(/);
    } else {
      assert.match(print, /ShowDialog[\s\S]*report\.PrintAsync\(/);
      assert.doesNotMatch(silent, /ShowDialog/);
      assert.match(silent, /report\.PrintAsync\(/);
    }
  });
}

test('订单模板引用随程序发布的只读 SQLite 文件，设计器注册 SQLite 驱动', () => {
  const project = read('SqlParameters/Demo.SqlParameters.csproj');
  const template = JSON.parse(read('SqlParameters/orders.artsreport.json'));
  const source = template.dataSources.find(s => s.name === 'Items');
  const connection = template.dataConnections.find(c => c.name === source.connectionName);
  assert.equal(source.kind, 'Sql');
  assert.equal(connection.provider, 'SQLiteDataConnection');
  assert.match(connection.connectionString, /^Data Source=sales\.db;Mode=ReadOnly;?$/i);
  assert.match(project, /Update="sales\.db"[^>]*CopyToOutputDirectory="PreserveNewest"[^>]*CopyToPublishDirectory="PreserveNewest"/);
  const db = readFileSync(new URL('../../demo/SqlParameters/sales.db', import.meta.url));
  assert.equal(db.subarray(0, 16).toString('ascii'), 'SQLite format 3\0');
  assert.match(read('SqlParameters/Data/SalesDatabase.cs'), /report\.DatabaseProviders\.Register\(new SqliteProviderFactory\(/);
});

test('订单设计可在 SQL 和模拟数据集间切换，预览和打印不携带设计数据', () => {
  const layout = read('SqlParameters/Views/DemoForm.Designer.cs');
  const code = read('SqlParameters/Views/DemoForm.cs');
  assert.match(layout, /queryData\.Checked = true/);
  assert.match(layout, /actions\.Controls\.Add\(sampleData\)/);
  assert.match(code, /sampleData\.DataBindings\.Add\([\s\S]*nameof\(OrderParameters\.UseSampleData\)/);
  const design = handler(code, 'DesignButton_Click');
  assert.match(design, /if \(!_input\.UseSampleData\) SalesDatabase\.Configure\(report\)/);
  assert.match(design, /PrepareDesignerPreviewAsync\(report\)[\s\S]*report\.DesignAsync\(\)/);
  assert.match(code, /OrderDesignData\.FromDataSet\(report, data\)[\s\S]*else[\s\S]*SalesDatabase\.CreateDesignerDataAsync\(report\)/);
  for (const action of ['Preview', 'Print', 'SilentPrint'])
    assert.doesNotMatch(handler(code, action + 'Button_Click'), /UseSampleData|SampleOrders|OrderDesignData/);
});

test('订单示例直接使用 NuGet 包内的设计器资源', () => {
  const project = read('SqlParameters/Demo.SqlParameters.csproj');
  assert.doesNotMatch(project, /<(?:Import|Target)\b|GeneratePathProperty|Include="ArtsReport\.Data"|host-bridge\.js|blazor\.boot\.json/i);
});

test('订单设计把模板查询和本次模拟参数交给 SQL 接口，查询列与结果行一起送入设计器', () => {
  const query = read('SqlParameters/Data/SalesDatabase.cs');
  const data = read('SqlParameters/Data/OrderDesignData.cs');
  assert.match(query, /report\.PreviewSqlQueryAsync\([\s\S]*Query = source\.Query,[\s\S]*Parameters = source\.Parameters,[\s\S]*ParameterValues = preview\.Parameters,/);
  assert.match(query, /preview\.AddTable\(source\.Name, result\.Columns[\s\S]*result\.Rows\)[\s\S]*return preview\.ToPreviewJson\(\)/);
  assert.match(data, /report\.GetParameterValue/);
  assert.match(data, /dataSources = _rows, parameters = Parameters/);
  assert.match(data, /_report\.RegisterDataSchema\(name, fields\)/);
});

test('四个按钮直接设置报表参数，模板通过表达式绑定同名 SQL 占位符', () => {
  const code = read('SqlParameters/Views/DemoForm.cs');
  const template = JSON.parse(read('SqlParameters/orders.artsreport.json'));
  const items = template.dataSources.find(source => source.name === 'Items');
  const names = ['OrderId', 'MinQuantity'];
  for (const name of names) {
    const parameter = items.parameters.find(p => p.name === '@' + name);
    assert.equal(parameter.expression, '[Parameters.' + name + ']');
    assert.equal(parameter.dataType, template.parameters.find(p => p.name === name).dataType);
  }
  assert.match(items.query, /WHERE\s+OrderId\s*=\s*@OrderId\s+AND\s+Quantity\s*>=\s*@MinQuantity\b/i);
  assert.match(code, /SalesDatabase\.CreateDesignerDataAsync\(report\)/);
  assert.match(code, /report\.SetDesignerPreviewDataAsync\(/);
  for (const action of ['Design', 'Preview', 'Print', 'SilentPrint']) {
    const body = handler(code, action + 'Button_Click');
    const setup = body.split(/report\.(?:Design|Show|Print)Async\(/)[0];
    assert.match(setup, /report\.LoadAsync\([\s\S]*SalesDatabase\.Configure\(report\)/);
    const calls = setup.matchAll(/^\s*report\.SetParameter\("([^"]+)",/gm);
    assert.deepEqual(Array.from(calls, match => match[1]), names, action);
    if (action !== 'Design') {
      assert.doesNotMatch(body, /DesignerData|DesignerPreview|RegisterData|RegisterJsonData/);
    }
  }
});

test('Web 按钮直接绑定 onclick，浏览器打印与静默提交分开', () => {
  const html = read('Web/wwwroot/index.html');
  const js = read('Web/wwwroot/app.js');
  for (const [id, call] of Object.entries({
    choose: 'file.click()', design: 'api/design', preview: 'run(showPreview)',
    print: 'contentWindow.print()', silentPrint: 'api/print'
  })) {
    assert.match(html, new RegExp('<button[^>]*id="' + id + '"'));
    const event = js.split("document.querySelector('#" + id + "').onclick =")[1];
    assert.ok(event?.split(/\n(?:document\.|file\.onchange|async function)/)[0].includes(call), id);
  }
});

test('Web 只引用 ASP.NET Core 包，设计、预览和静默打印复用同一份业务数据', () => {
  const project = read('Web/Demo.Web.csproj');
  assert.deepEqual([...project.matchAll(/<PackageReference Include="([^"]+)"/g)].map(m => m[1]), ['ArtsReport.AspNetCore']);
  const server = read('Web/Program.cs');
  assert.match(server, /builder\.Services\.AddArtsReport\(\)[\s\S]*app\.MapArtsReport\("\/designer"\)/);
  assert.doesNotMatch(server, /PhysicalFileProvider|SetDesignerPreviewDataAsync|MemoryCache|X-ArtsReport-Session/);
  assert.doesNotMatch(read('Web/wwwroot/app.js'), /X-ArtsReport-Session|enableSaving|openWithPreviewData/);
  for (const action of ['DesignAsync', 'PreviewAsync', 'PrintAsync']) {
    const [setup, result] = server.split('report.' + action + '(');
    assert.ok(result, action);
    assert.match(setup, /new WebReport\(\)[\s\S]*report\.LoadContentAsync\([\s\S]*report\.RegisterJsonData\("Items",/);
  }
  assert.match(server, /action != "print"[\s\S]*report\.GetPrintersAsync\([\s\S]*p\.IsDefault[\s\S]*report\.PrintAsync\(new PrintOptions \{ PrinterName = printer\.Name \}/);
});

test('C++ 对话框资源的按钮分别进入对应的 On 事件', () => {
  const layout = read('Cpp/ReportDialog.rc');
  const code = read('Cpp/main.cpp');
  for (const [id, name, call] of [
    ['IDC_SELECT_FILE', 'OnSelectFile', 'GetOpenFileNameW('],
    ['IDC_DESIGN', 'OnDesign', 'report.Design()'],
    ['IDC_PREVIEW', 'OnPreview', 'report.Show()'],
    ['IDC_PRINT', 'OnPrint', 'report.Print(printer)'],
    ['IDC_SILENT_PRINT', 'OnSilentPrint', 'report.Print()']
  ]) {
    assert.match(layout, new RegExp('PUSHBUTTON[^\\n]*,\\s*' + id + ','));
    assert.match(code, new RegExp('case ' + id + ':[^\\n]*\\b' + name + '\\('));
    const body = handler(code, name);
    assert.ok(body.includes(call), name);
    if (name !== 'OnSelectFile') {
      const output = name === 'OnDesign' ? 'report.DesignWithPreviewData()' : call;
      assert.ok(body.includes(output), name);
      assert.match(body.split(output)[0], /report\.Load\(selectedFile\)[\s\S]*report\.RegisterData\([^;]*\bitems\b/, name);
    }
  }
});
