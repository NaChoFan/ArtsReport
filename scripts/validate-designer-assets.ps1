<#
.SYNOPSIS
核验独立设计器宿主实际HTTP传输的入口、WASM启动资源和哈希，不代替浏览器交互验收。
.DESCRIPTION
只访问明确回环地址，不写入文件、不启动/停止宿主、不读取用户模板。
根据当前blazor.boot.json逐项核验资源，检测旧构建混用、HTML fallback、损坏/截断及缓存/Range行为。
#>
param(
    [string]$BaseUrl = "http://127.0.0.1:5178/",
    [string]$ExpectedBuild = "",
    [int]$TimeoutSeconds = 30
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
[Uri]$endpoint = $BaseUrl.TrimEnd('/') + '/'
if (-not $endpoint.IsAbsoluteUri -or -not $endpoint.IsLoopback -or $endpoint.Scheme -notin @('http', 'https')) {
    throw "设计器验证只允许明确的HTTP(S)回环宿主地址。"
}
if ($TimeoutSeconds -le 0) { throw "请求超时必须大于零。" }

$handler = [System.Net.Http.HttpClientHandler]::new()
# 避免系统代理把本地模板宿主请求送到外部；仅验证原始响应字节，不要求压缩变体。
$handler.UseProxy = $false
$handler.AllowAutoRedirect = $false
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds($TimeoutSeconds)

# 脚本为同步命令行门禁；网络字节入口集中在此，不复制资源传输/状态码处理。
function Get-DesignerResponse([string]$Path, [string]$Range = '') {
    $uri = [Uri]::new($endpoint, $Path)
    if ($uri.Authority -ne $endpoint.Authority -or -not $uri.AbsolutePath.StartsWith($endpoint.AbsolutePath, [StringComparison]::Ordinal)) {
        throw "资源路径不能离开指定宿主根路径：$Path"
    }
    $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Get, $uri)
    try {
        if ($Range) { [void]$request.Headers.TryAddWithoutValidation('Range', $Range) }
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            $bytes = $response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
            return [pscustomobject]@{ Status = [int]$response.StatusCode; Bytes = $bytes; Mime = [string]$response.Content.Headers.ContentType; Cache = [string]$response.Headers.CacheControl; ContentRange = [string]$response.Content.Headers.ContentRange }
        }
        finally { $response.Dispose() }
    }
    finally { $request.Dispose() }
}

# 启动清单中的地域程序集是嵌套对象，其余资源是文件→哈希；递归保留真实相对目录。
function Get-DesignerResources([object]$Node, [string]$Prefix = '') {
    foreach ($property in $Node.PSObject.Properties) {
        if ($property.Value -is [string]) {
            if ($property.Value.StartsWith('sha256-', [StringComparison]::Ordinal) -and $property.Name -ne 'hash') {
                [pscustomobject]@{ Path = $Prefix + $property.Name; Hash = $property.Value }
            }
        }
        elseif ($null -ne $property.Value -and $property.Value -is [pscustomobject]) {
            Get-DesignerResources $property.Value ($Prefix + $property.Name + '/')
        }
    }
}

try {
    $index = Get-DesignerResponse ''
    if ($index.Status -ne 200 -or $index.Mime -notlike 'text/html*' -or $index.Cache -notmatch 'no-store') { throw "入口状态/MIME/禁旧缓存策略不正确。" }
    $html = [Text.Encoding]::UTF8.GetString($index.Bytes)
    $buildMatch = [regex]::Match($html, 'name="artsreport-designer-build"\s+content="([^"]+)"')
    if (-not $buildMatch.Success) { throw "入口缺少构建标记。" }
    $build = $buildMatch.Groups[1].Value
    if ($ExpectedBuild -and $build -ne $ExpectedBuild) { throw "构建版本不符：期待$ExpectedBuild，实际$build。" }
    $entryAssets = @([regex]::Matches($html, '(?i)(?:href|src)="([^"]+\.(?:css|js)(?:\?[^"]*)?)"') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
    if ($entryAssets.Count -eq 0) { throw "入口未引用脚本/样式资源。" }
    foreach ($path in $entryAssets) {
        $entryAsset = Get-DesignerResponse $path
        if ($entryAsset.Status -ne 200 -or $entryAsset.Bytes.Length -eq 0 -or $entryAsset.Mime -like 'text/html*') { throw "入口脚本/样式缺失或返回HTML：$path" }
        if ($path -match '\.css(?:\?|$)' -and $entryAsset.Mime -notlike 'text/css*') { throw "样式MIME不正确：$path" }
        if ($path -match '\.js(?:\?|$)' -and $entryAsset.Mime -notmatch '^(text|application)/(javascript|x-javascript)') { throw "脚本MIME不正确：$path" }
        $expectedCache = if ($path.StartsWith('_framework/', [StringComparison]::Ordinal)) { 'no-cache' } else { 'no-store' }
        if ($entryAsset.Cache -notmatch $expectedCache) { throw "入口资源缓存策略不正确：$path" }
    }
    $boot = Get-DesignerResponse '_framework/blazor.boot.json'
    if ($boot.Status -ne 200 -or $boot.Mime -notlike 'application/json*' -or $boot.Cache -notmatch 'no-cache') { throw "启动清单状态/MIME/重验证缓存策略不正确。" }
    $manifest = [Text.Encoding]::UTF8.GetString($boot.Bytes) | ConvertFrom-Json
    $resources = @()
    foreach ($category in $manifest.resources.PSObject.Properties) {
        # 顶层字段是资源类别而非URL目录；卫星程序集的地域字段才进入路径。
        if ($category.Value -is [pscustomobject]) { $resources += @(Get-DesignerResources $category.Value) }
    }
    if (-not ($resources | Where-Object Path -eq 'dotnet.native.wasm')) { throw "启动清单缺少原生WASM运行时。" }
    [long]$totalBytes = 0
    $hashAlgorithm = [Security.Cryptography.SHA256]::Create()
    try {
        foreach ($resource in $resources) {
            if ($resource.Path -match '[?#\\]|(^|/)\.\.?(/|$)') { throw "启动清单资源路径无效：$($resource.Path)" }
            $asset = Get-DesignerResponse ('_framework/' + $resource.Path)
            if ($asset.Status -ne 200 -or $asset.Bytes.Length -eq 0 -or $asset.Mime -like 'text/html*') { throw "启动资源缺失或返回HTML：$($resource.Path)" }
            $actual = 'sha256-' + [Convert]::ToBase64String($hashAlgorithm.ComputeHash($asset.Bytes))
            if ($actual -ne $resource.Hash) { throw "启动资源哈希不符或传输截断：$($resource.Path)" }
            if ($resource.Path.EndsWith('.wasm', [StringComparison]::Ordinal)) {
                if ($asset.Mime -notlike 'application/wasm*' -or $asset.Bytes.Length -lt 8 -or [BitConverter]::ToString($asset.Bytes, 0, 4) -ne '00-61-73-6D') { throw "WASM资源MIME/头部错误：$($resource.Path)" }
            }
            if ($asset.Cache -notmatch 'no-cache') { throw "启动资源未启用重验证缓存：$($resource.Path)" }
            $totalBytes += $asset.Bytes.Length
        }
    }
    finally { $hashAlgorithm.Dispose() }
    $range = Get-DesignerResponse '_framework/dotnet.native.wasm' 'bytes=0-7'
    if ($range.Status -ne 206 -or $range.Bytes.Length -ne 8 -or $range.ContentRange -notmatch '^bytes 0-7/[0-9]+$' -or [BitConverter]::ToString($range.Bytes, 0, 4) -ne '00-61-73-6D') { throw "WASM Range分段响应无效。" }
    [pscustomobject]@{ Build = $build; EntryAssets = $entryAssets.Count; Resources = $resources.Count; VerifiedBytes = $totalBytes; Range = '206 bytes=0-7'; Scope = 'HTTP入口/启动资源完整性；不代表浏览器交互验收' }
}
finally { $client.Dispose() }
