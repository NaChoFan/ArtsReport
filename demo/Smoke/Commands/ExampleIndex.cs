using System.Net;
using System.Text;
using Demo.Examples.Catalog;

namespace Demo.Smoke.Commands;

/// <summary>
/// 为批量离线运行的示例生成一份可搜索、带参数说明、预期效果与可折叠源码的静态 HTML 目录页。
/// </summary>
internal static class ExampleIndex
{
    /// <summary>
    /// 将本次批量生成的全部示例写入 <c>index.html</c>，源码按 HTML 安全编码输出。
    /// </summary>
    /// <param name="outputDirectory">本次批量运行的独立输出目录。</param>
    /// <param name="examples">已成功生成的示例描述符清单。</param>
    /// <returns>生成的静态目录页绝对路径。</returns>
    internal static async Task<string> WriteAsync(string outputDirectory, IReadOnlyList<ExampleDescriptor> examples)
    {
        var html = new StringBuilder();
        html.AppendLine("""
            <!doctype html>
            <html lang="zh-CN">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>ArtsReport 离线示例与 API 源码目录</title>
              <style>
                :root { color-scheme: light; font-family: "Segoe UI", "Microsoft YaHei UI", sans-serif; color: #162436; background: #f4f7fb; }
                * { box-sizing: border-box; }
                body { margin: 0; padding: 32px 24px 64px; max-width: 1120px; margin-inline: auto; }
                header { margin-bottom: 24px; }
                h1 { margin: 0 0 8px; font-size: 28px; }
                .subtitle { margin: 0 0 16px; color: #4c6279; }
                #search { width: 100%; max-width: 440px; padding: 10px 14px; border: 1px solid #c7d4e2; border-radius: 8px; font: inherit; background: #fff; }
                .card { background: #fff; border: 1px solid #dbe4ee; border-radius: 12px; padding: 18px 20px; margin-bottom: 16px; }
                .card-head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 10px; }
                .badge { display: inline-block; padding: 2px 9px; border-radius: 999px; background: #e6f4f7; color: #0f5d6e; font-size: 12px; font-weight: 600; margin-right: 8px; }
                .title { font-size: 17px; font-weight: 600; }
                .file-link { color: #0b697c; font-weight: 600; text-decoration: none; padding: 5px 12px; border: 1px solid #b5d8df; border-radius: 6px; background: #f2fafb; }
                .file-link:hover { background: #dff2f6; }
                .api { margin: 10px 0; padding: 8px 12px; border-radius: 6px; background: #f5f8fc; font: 13px/1.5 Consolas, monospace; color: #1b445e; overflow-x: auto; }
                .desc { margin: 6px 0; color: #30455a; }
                .effect { margin: 6px 0 10px; padding: 8px 12px; border-left: 3px solid #167c8f; background: #f3fafb; color: #1b4f5c; font-size: 14px; }
                table { width: 100%; border-collapse: collapse; margin: 10px 0; font-size: 13px; }
                th, td { text-align: left; padding: 6px 10px; border-bottom: 1px solid #e6edf4; }
                th { background: #f8fafd; color: #475d73; }
                code { font-family: Consolas, monospace; background: #eef3f8; padding: 1px 5px; border-radius: 4px; }
                details { margin-top: 10px; }
                summary { cursor: pointer; font-weight: 600; color: #0f5d6e; }
                pre { margin: 10px 0 0; padding: 14px; background: #0f172a; color: #e2e8f0; border-radius: 8px; overflow: auto; font: 13px/1.6 Consolas, monospace; }
              </style>
            </head>
            <body>
              <header>
                <h1>ArtsReport 离线示例与 API 源码目录</h1>
                <p class="subtitle">点击右侧文件名查看实际产出结果，每张卡片清晰说明用途、参数、调用效果与可直接复制的真实编译源码。</p>
                <input id="search" type="search" placeholder="按标题、分类、API 或文件名筛选示例…">
              </header>
              <main id="cards">
            """);

        foreach (ExampleDescriptor item in examples)
        {
            string fileName = item.DefaultFileName ?? item.Id;
            string encodedFile = WebUtility.HtmlEncode(fileName);
            string encodedTitle = WebUtility.HtmlEncode(item.Title);
            string encodedCategory = WebUtility.HtmlEncode(item.CategoryDisplayName);
            string encodedApi = WebUtility.HtmlEncode(item.ApiSignature);
            string encodedSummary = WebUtility.HtmlEncode(item.Summary);
            string encodedEffect = WebUtility.HtmlEncode(item.ExpectedEffect);
            string encodedSourcePath = WebUtility.HtmlEncode(item.SourceFileDisplayName);
            string encodedSource = WebUtility.HtmlEncode(item.ReadSource());

            html.AppendLine($"""
                <article class="card" data-search="{WebUtility.HtmlEncode($"{item.CategoryDisplayName} {item.Title} {item.ApiSignature} {fileName}")}">
                  <div class="card-head">
                    <div><span class="badge">{encodedCategory}</span><span class="title">{encodedTitle}</span></div>
                    <a class="file-link" href="{encodedFile}">打开产物：{encodedFile}</a>
                  </div>
                  <div class="api">{encodedApi}</div>
                  <p class="desc"><strong>用途：</strong>{encodedSummary}</p>
                  <div class="effect"><strong>调用效果：</strong>{encodedEffect}</div>
                """);

            if (item.Parameters.Count > 0)
            {
                html.AppendLine("  <table><thead><tr><th>参数名</th><th>类型</th><th>默认值</th><th>说明</th></tr></thead><tbody>");
                foreach (ExampleParameterSpec parameter in item.Parameters)
                {
                    html.AppendLine(
                        $"    <tr><td><code>{WebUtility.HtmlEncode(parameter.Name)}</code></td>" +
                        $"<td><code>{WebUtility.HtmlEncode(parameter.TypeName)}</code></td>" +
                        $"<td><code>{WebUtility.HtmlEncode(parameter.DefaultValue)}</code></td>" +
                        $"<td>{WebUtility.HtmlEncode(parameter.Description)}</td></tr>");
                }
                html.AppendLine("  </tbody></table>");
            }

            html.AppendLine($"""
                  <details>
                    <summary>查看完整 C# 示例源码（{encodedSourcePath}）</summary>
                    <pre>{encodedSource}</pre>
                  </details>
                </article>
                """);
        }

        html.AppendLine("""
              </main>
              <script>
                const search = document.getElementById('search');
                const cards = Array.from(document.querySelectorAll('.card'));
                search.addEventListener('input', () => {
                  const keyword = search.value.trim().toLowerCase();
                  for (const card of cards) {
                    const haystack = (card.dataset.search || '').toLowerCase();
                    card.hidden = keyword.length > 0 && !haystack.includes(keyword);
                  }
                });
              </script>
            </body>
            </html>
            """);

        string indexPath = Path.Combine(outputDirectory, "index.html");
        await File.WriteAllTextAsync(indexPath, html.ToString(), Encoding.UTF8).ConfigureAwait(false);
        return indexPath;
    }
}
