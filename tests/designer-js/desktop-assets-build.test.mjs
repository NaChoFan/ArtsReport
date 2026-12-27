import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

// 用真实MSBuild执行产品targets，但不导入SDK、不还原/发布WASM，只创建本测试拥有的小型临时资产。
const targets = fileURLToPath(new URL('../../src/desktop-designer-assets.targets', import.meta.url));
const xml = value => value.replaceAll('&', '&amp;').replaceAll('"', '&quot;').replaceAll('<', '&lt;');

function designerFiles(wwwroot) {
    fs.mkdirSync(path.join(wwwroot, '_framework'), { recursive: true });
    fs.writeFileSync(path.join(wwwroot, 'index.html'), 'synthetic-only');
    fs.writeFileSync(path.join(wwwroot, '_framework', 'blazor.boot.json'), '{}');
}

function evaluate(project, ...args) {
    const result = spawnSync('dotnet', ['msbuild', project, '-nologo', ...args],
        { encoding: 'utf8', timeout: 30000, windowsHide: true });
    assert.equal(result.status, 0, `${result.error ?? ''}\n${result.stdout}\n${result.stderr}`);
    return JSON.parse(result.stdout);
}

function probe(existing) {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'artsreport-assets-probe-'));
    try {
        const assets = path.join(root, 'assets');
        if (existing) designerFiles(path.join(assets, 'wwwroot'));
        const project = path.join(root, 'probe.proj');
        const resultFile = path.join(root, 'items.txt');
        fs.writeFileSync(project, `<Project>
  <Import Project="${xml(targets)}" />
  <PropertyGroup><DesignTimeBuild>true</DesignTimeBuild><ArtsReportDesignerRoot>${xml(assets)}${path.sep}</ArtsReportDesignerRoot></PropertyGroup>
  <Target Name="Probe" DependsOnTargets="PrepareArtsReportDesignerAssets">
    <WriteLinesToFile File="${xml(resultFile)}" Lines="@(Content->'%(Link)|%(CopyToOutputDirectory)|%(CopyToPublishDirectory)')" Overwrite="true" />
  </Target>
</Project>`);
        const run = spawnSync('dotnet', ['msbuild', project, '-t:Probe', '-nologo', '-v:minimal'], { encoding: 'utf8', timeout: 30000, windowsHide: true });
        assert.equal(run.status, 0, `${run.error ?? ''}\n${run.stdout}\n${run.stderr}`);
        return fs.existsSync(resultFile) ? fs.readFileSync(resultFile, 'utf8').trim().split(/\r?\n/).filter(Boolean) : [];
    } finally {
        // 只清本测试mkdtemp返回的专属目录，不删除任何产品输出或ReportTemp。
        fs.rmSync(root, { recursive: true, force: true });
    }
}

test('诊断编译仍登记已有设计器Content，避免IncrementalClean误删运行资源', () => {
    const lines = probe(true).map(line => line.replaceAll('\\', '/')).sort();
    assert.deepEqual(lines, [
        'designer/_framework/blazor.boot.json|PreserveNewest|PreserveNewest',
        'designer/index.html|PreserveNewest|PreserveNewest'
    ]);
});

test('首次IDE设计期缺少发布资源仍可求值，不触发发布或伪造资产', () => {
    assert.deepEqual(probe(false), []);
});

test('并行生成的三个桌面宿主各自使用独立的设计器中间目录和发布目录', () => {
    const directories = new Set();
    for (const host of ['WinForms', 'Wpf', 'Avalonia']) {
        const name = `ArtsReport.${host}`;
        const project = path.join(path.dirname(targets), name, `${name}.csproj`);
        const { ArtsReportDesignerBuild, ArtsReportDesignerRoot } =
            evaluate(project, '-getProperty:ArtsReportDesignerBuild,ArtsReportDesignerRoot').Properties;
        for (const directory of [ArtsReportDesignerBuild, ArtsReportDesignerRoot]) {
            assert.ok(path.isAbsolute(directory));
            directories.add(path.resolve(directory));
        }
    }
    assert.equal(directories.size, 6);
});

test('共用设计器包保留目录结构，宿主构建和发布均输出 designer 且不重复打包', () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'artsreport-assets-package-'));
    try {
        const wwwroot = path.join(root, 'wwwroot');
        designerFiles(wwwroot);
        const id = 'ArtsReport.Designer.Assets';
        const project = path.join(path.dirname(targets), id, `${id}.csproj`);
        const files = evaluate(project, '-t:CollectArtsReportDesignerPackageFiles', '-getItem:None',
            `-p:ArtsReportDesignerWwwRoot=${wwwroot}`).Items.None;
        // 按真实 MSBuild 打包项搭建最小安装目录，确保测试的导入路径与包内路径一致。
        for (const file of files.filter(item => item.Pack === 'true' && /^(tools|buildTransitive)\//.test(item.PackagePath))) {
            const destination = path.join(root, file.PackagePath);
            fs.mkdirSync(path.dirname(destination), { recursive: true });
            fs.copyFileSync(file.FullPath, destination);
        }
        const consumer = path.join(root, 'consumer.proj');
        fs.writeFileSync(consumer, `<Project><Import Project="buildTransitive/${id}.targets" /></Project>`);
        const content = evaluate(consumer, '-getItem:Content').Items.Content;
        assert.deepEqual(content.map(item => item.Link.replaceAll('\\', '/')).sort(),
            ['designer/_framework/blazor.boot.json', 'designer/index.html']);
        for (const item of content) {
            assert.equal(item.CopyToOutputDirectory, 'PreserveNewest');
            assert.equal(item.CopyToPublishDirectory, 'PreserveNewest');
            assert.equal(item.Pack, 'false');
        }
    } finally {
        fs.rmSync(root, { recursive: true, force: true });
    }
});

test('桌面包传递同版本的设计器和 Windows 宿主所需的 WebView2 构建规则', () => {
    for (const host of ['WinForms', 'Wpf', 'Avalonia']) {
        const name = `ArtsReport.${host}`;
        const project = path.join(path.dirname(targets), name, `${name}.csproj`);
        const packages = evaluate(project, '-p:ArtsReportUseDesignerPackage=true', '-p:Version=0.1.0-probe',
            '-getItem:PackageReference').Items.PackageReference;
        const assets = packages.find(p => p.Identity === 'ArtsReport.Designer.Assets');
        assert.equal(assets?.Version, '0.1.0-probe');
        assert.doesNotMatch(assets.PrivateAssets ?? '', /buildTransitive|all/i);
        if (host === 'Avalonia') continue;
        const webview = packages.find(p => p.Identity === 'Microsoft.Web.WebView2');
        assert.ok(webview);
        assert.doesNotMatch(webview.PrivateAssets ?? '', /buildTransitive|all/i);
        const sourcePackages = evaluate(project, '-getItem:PackageReference').Items.PackageReference;
        assert.equal(sourcePackages.some(p => p.Identity === 'ArtsReport.Designer.Assets'), false);
        assert.match(sourcePackages.find(p => p.Identity === 'Microsoft.Web.WebView2').PrivateAssets, /buildTransitive/i);
    }
});

test('WebView2 只在纯 WinForms 宿主移除额外 WPF 引用，混合宿主仍可使用两种控件', () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'artsreport-webview2-reference-'));
    try {
        const id = 'ArtsReport.WinForms';
        const rule = path.join(path.dirname(targets), id, 'buildTransitive', `${id}.targets`);
        const project = path.join(root, 'consumer.proj');
        fs.writeFileSync(project, `<Project>
  <PropertyGroup><UseWindowsForms>true</UseWindowsForms></PropertyGroup>
  <Import Project="${xml(rule)}" />
  <ItemGroup>
    <Reference Include="Microsoft.Web.WebView2.Core.dll;Microsoft.Web.WebView2.WinForms.dll;Microsoft.Web.WebView2.Wpf.dll" />
  </ItemGroup>
  <Target Name="ResolveAssemblyReferences" />
</Project>`);
        const references = wpf => evaluate(project, '-t:ResolveAssemblyReferences', `-p:UseWPF=${wpf}`,
            '-getItem:Reference').Items.Reference.map(reference => reference.Filename);
        const common = ['Microsoft.Web.WebView2.Core', 'Microsoft.Web.WebView2.WinForms'];
        assert.deepEqual(references(false), common);
        assert.deepEqual(references(true), [...common, 'Microsoft.Web.WebView2.Wpf']);
    } finally {
        fs.rmSync(root, { recursive: true, force: true });
    }
});
