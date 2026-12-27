import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const readRepoFile = relativePath => readFile(new URL('../../' + relativePath, import.meta.url), 'utf8');

test('托管 Demo 仅通过 NuGet 引用产品，不从仓库复制 DLL 或设计器产物', async () => {
  const solution = await readRepoFile('demo/ArtsReport.Demos.slnx');
  const projects = [...solution.matchAll(/<Project Path="([^"]+\.csproj)"/g)].map(match => match[1]);
  assert.ok(projects.includes('QuickStart/Demo.QuickStart.csproj'));
  for (const path of [...projects, 'Directory.Build.props', 'Directory.Build.targets']) {
    const xml = await readRepoFile('demo/' + path);
    assert.doesNotMatch(xml, /<(?:ProjectReference|Reference)\b|ArtsReportDllDirectory|\.artifacts[\\/]desktop-ui/, path);
    if (!path.endsWith('.csproj')) continue;
    const platform = path.split('/')[0];
    const entry = ['Wpf', 'WinForms', 'Avalonia'].includes(platform) ? platform : 'Integration';
    assert.ok(xml.includes(`<PackageReference Include="ArtsReport.${entry}" Version="$(ArtsReportPackageVersion)"`), path);
  }
});

test('设计器面板将保存回执严格绑定到当前模板编号与实例，旧实例晚到保存不污染新会话', async () => {
  const calls = [];
  const transports = [];
  const acks = [];
  let designCount = 0;
  let releaseFirstSave;

  const storage = new Map();
  globalThis.localStorage = {
    getItem: key => storage.get(key) ?? null,
    setItem: (key, value) => storage.set(key, String(value))
  };
  globalThis.crypto ??= { randomUUID: () => '12345678-1234-1234-1234-123456789abc' };
  globalThis.fetch = async (path, options) => {
    calls.push({ path, options });
    if (path === '/api/design') {
      const id = ++designCount === 1 ? 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa' : 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb';
      return Response.json({ templateId: id, path: `ReportTemp/${id}.json`, content: `template-${designCount}` });
    }
    if (path === '/api/save') {
      const body = JSON.parse(options.body);
      if (body.templateId === 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa') {
        return await new Promise(resolve => {
          releaseFirstSave = () =>
            resolve(Response.json({ templateId: body.templateId, path: 'ReportTemp/A.json' }));
        });
      }
      return Response.json({ templateId: body.templateId, path: 'ReportTemp/B.json' });
    }
    throw new Error('Unexpected fetch: ' + path);
  };

  const designerModule = await import(
    new URL('../../demo/Web/wwwroot/js/designer-panel.js', import.meta.url).href
  );

  let currentVersion = 1;
  const savedMessages = [];
  const opened = [];

  const frame = {};
  frame.contentWindow = {
    artsReportHost: {
      ready: Promise.resolve(),
      open: async (...args) => {
        opened.push(args);
        return true;
      },
      enableSaving: async (_, send) => transports.push(send),
      finishSave: (...args) => acks.push(args)
    }
  };
  Object.defineProperty(frame, 'src', {
    set(value) {
      this.address = value;
      queueMicrotask(() => this.onload());
    }
  });

  await designerModule.mountDesignerSession({
    frame,
    isCurrent: () => currentVersion === 1,
    onSaved: msg => savedMessages.push(msg),
    onError: error => {
      throw error;
    }
  });

  assert.deepEqual(opened[0], ['template-1', 'report.artsreport.json']);

  // 触发旧实例保存，在其完成前切换到新设计实例。
  const pendingFirstSave = transports[0]({ id: 'save-1', copy: false, content: 'A-edited' });
  await new Promise(resolve => setImmediate(resolve));

  currentVersion = 2;
  await designerModule.mountDesignerSession({
    frame,
    isCurrent: () => currentVersion === 2,
    onSaved: msg => savedMessages.push(msg),
    onError: error => {
      throw error;
    }
  });

  releaseFirstSave();
  await pendingFirstSave;
  // 旧实例回执不刷新新界面提示，也不覆盖 localStorage 中的新模板编号。
  assert.equal(savedMessages.length, 0);
  assert.equal(storage.get('artsReport.templateId'), 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb');

  await transports[1]({ id: 'save-2', copy: false, content: 'B-edited' });
  assert.equal(savedMessages.length, 1);
  assert.match(savedMessages[0], /B\.json/);
  assert.equal(acks.length, 2);
  assert.equal(acks[0][2], 'saved');
  assert.equal(acks[1][2], 'saved');
});

test('WPF 与 Avalonia 采用标准 MVVM 与声明式 UI，纯报表调用与界面外壳解耦且不引用旧共享项目', async () => {
  for (const platform of ['Wpf', 'Avalonia']) {
    const extension = platform === 'Wpf' ? 'xaml' : 'axaml';
    const view = await readRepoFile(`demo/${platform}/Views/MainWindow.${extension}`);
    const codeBehind = await readRepoFile(`demo/${platform}/Views/MainWindow.${extension}.cs`);
    const viewModel = await readRepoFile(`demo/${platform}/ViewModels/MainWindowViewModel.cs`);
    const pureExamples = await readRepoFile(`demo/${platform}/Examples/DesktopReportExamples.cs`);
    const project = await readRepoFile(`demo/${platform}/Demo.${platform}.csproj`);

    assert.match(view, /ItemsSource="\{Binding FilteredExamples\}"/);
    assert.match(view, /ItemsSource="\{Binding ParameterInputs\}"/);
    assert.match(view, /Command="\{Binding RunExampleCommand\}"/);
    assert.match(codeBehind, /DataContext\s*=\s*new MainWindowViewModel/);
    assert.doesNotMatch(codeBehind, /new Report\(/, `${platform} code-behind 不应直接堆叠报表调用`);
    assert.match(viewModel, /DesktopExampleCatalogFactory\.Create/);

    // 纯净示例文件必须直接调用产品 Report.ShowAsync / DesignAsync / PrepareAsync，不含 UI 控件或适配服务。
    assert.match(pureExamples, /await report\.ShowAsync\(/);
    assert.match(pureExamples, /await report\.PrepareAsync\(/);
    assert.match(pureExamples, /await report\.ShowPreparedAsync\(/);
    assert.match(pureExamples, /await report\.SetDesignerPreviewDataAsync\(/);
    assert.match(pureExamples, /await report\.DesignAsync\(/);
    assert.doesNotMatch(pureExamples, /Demo\.Shared|Demo\.Business|MainWindowViewModel|IReportWindowService/);
    assert.doesNotMatch(project, /<ProjectReference[^>]*Demo\.(WebSupport|Shared|Business)/);
  }

  const solution = await readRepoFile('demo/ArtsReport.Demos.slnx');
  assert.doesNotMatch(solution, /Business\/|Shared\//);
});

test('WinForms 保留标准 Designer.cs 静态布局且将纯净报表调用抽离到独立示例类', async () => {
  const pureExamples = await readRepoFile('demo/WinForms/Examples/DesktopReportExamples.cs');
  const formCode = await readRepoFile('demo/WinForms/Views/DemoForm.cs');
  const designer = await readRepoFile('demo/WinForms/Views/DemoForm.Designer.cs');

  assert.match(pureExamples, /await report\.ShowAsync\(/);
  assert.match(pureExamples, /await report\.DesignAsync\(/);
  assert.match(pureExamples, /await report\.SetDesignerPreviewDataAsync\(/);
  assert.match(designer, /InitializeComponent\(\)/);
  assert.match(formCode, /DesktopExampleCatalogFactory\.Create/);
  assert.doesNotMatch(pureExamples, /MessageBox|SaveFileDialog|OpenFileDialog/);
});

test('C++ Demo 展示完整用途/参数/效果元数据并直连产品 Native DLL 与 DesktopHost', async () => {
  const examples = await readRepoFile('demo/Cpp/Examples.cpp');
  const explorer = await readRepoFile('demo/Cpp/Explorer.cpp');
  const sdk = await readRepoFile('sdk/cpp/ProductWindow.cpp');
  const api = await readRepoFile('sdk/cpp/Report.cpp');

  assert.match(examples, /GetNativeExampleCatalog/);
  assert.match(examples, /RunPreviewReportExample/);
  assert.match(examples, /RunDesignBlankTemplateExample/);
  assert.match(explorer, /FormatOverviewText/);
  assert.match(explorer, /ReadEmbeddedExampleSource/);
  assert.doesNotMatch(sdk + api, /Demo\.Wpf|--design-template/);
  assert.match(api, /ArtsReport\.DesktopHost\.exe/);
  assert.match(sdk, /CallWindow\(L"--show-stdin"\)/);
  assert.match(sdk, /CallWindow\(L"--design-stdin"\)/);
});
