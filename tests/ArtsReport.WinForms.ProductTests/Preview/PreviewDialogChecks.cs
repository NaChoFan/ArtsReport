using ArtsReport.Desktop.Shared.Preview;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using ArtsReport.WinForms.Views;

namespace ArtsReport.WinForms.ProductTests.Preview;

/// <summary>在真实 WinForms 布局完成后检查预览设置，避免只验证参数而遗漏输入框被窗口裁掉的问题。</summary>
internal static class PreviewDialogChecks
{
    /// <summary>在独立 STA 线程创建不可见窗体，失败时将原始异常传给产品测试入口。</summary>
    /// <param name="check">记录每项布局断言，失败时抛出包含控件信息的异常。</param>
    /// <returns>两个窗体均释放后完成的任务，超时不会阻止测试进程退出。</returns>
    internal static Task RunAsync(Action<bool, string> check)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                CheckContinuation(check);
                CheckExport(check);
                done.SetResult();
            }
            catch (Exception error) { done.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    /// <summary>切换纸面定位方式时，只显示对应输入项，返回按行定位应保留刚才编辑的行号。</summary>
    /// <param name="check">产品测试入口提供的断言。</param>
    private static void CheckContinuation(Action<bool, string> check)
    {
        using var dialog = PreviewSettingsDialog.CreateContinuation(new ContinuationDraft(null, null));
        ShowOffscreen(dialog);
        string[] byRow = ["已印记录数", "定位方式", "起始行号", "首行距纸顶 (mm)", "行距 (mm)"];
        CheckLayout(dialog, check, byRow);
        var mode = Descendants(dialog).OfType<ComboBox>().Single(box => box.Visible);
        var row = Descendants(dialog).OfType<TextBox>().Single(box => box.AccessibleName == "起始行号");
        row.Text = "7";
        mode.SelectedIndex = 1;
        CheckLayout(dialog, check, "已印记录数", "定位方式", "起点距纸顶 (mm)");
        mode.SelectedIndex = 0;
        CheckLayout(dialog, check, byRow);
        check(row.Text == "7", "切换断打定位方式后丢失了已输入的行号。");
    }

    /// <summary>检查导出窗口由单行切换到工作簿设置并收起的布局，全程不进入文件选择。</summary>
    /// <param name="check">产品测试入口提供的断言。</param>
    private static void CheckExport(Action<bool, string> check)
    {
        using var dialog = PreviewSettingsDialog.CreateExport(new PreviewExportOptions { Format = RenderFormat.Pdf });
        ShowOffscreen(dialog);
        var format = Descendants(dialog).OfType<ComboBox>().Single(box => box.Visible);
        CheckLayout(dialog, check, "文件格式");
        // 把透明窗口放到工作区底部，验证从单行设置展开时操作栏仍在屏幕内。
        var area = Screen.PrimaryScreen!.WorkingArea;
        dialog.Location = new Point(area.Left, area.Bottom - dialog.Height);
        format.SelectedItem = RenderFormat.Xlsx;
        CheckLayout(dialog, check, "文件格式", "冻结行数", "冻结列数", "逐表冻结", "打印缩放", "单元格留白", "富文本");
        check(dialog.Height > area.Height || dialog.Bottom <= area.Bottom, "展开 XLSX 设置后操作栏超出屏幕工作区。");
        format.SelectedItem = RenderFormat.Ods;
        CheckLayout(dialog, check, "文件格式", "冻结行数", "冻结列数", "逐表冻结");
        format.SelectedItem = RenderFormat.Pdf;
        CheckLayout(dialog, check, "文件格式");
    }

    /// <summary>实际创建窗口句柄并触发首次显示布局，避免仅检查构造时的设计尺寸。</summary>
    /// <param name="dialog">由产品工厂构造、由调用方释放的设置窗体。</param>
    private static void ShowOffscreen(Form dialog)
    {
        dialog.Opacity = 0;
        dialog.StartPosition = FormStartPosition.Manual;
        var desktop = SystemInformation.VirtualScreen;
        dialog.Location = new Point(desktop.Left - desktop.Width, desktop.Top);
        dialog.Show();
    }

    /// <summary>检查可编辑字段、逐层容器裁剪和按钮换行，防止外层窗体过窄而内部控件仍有正常宽度。</summary>
    /// <param name="dialog">已创建句柄的真实设置窗体。</param>
    /// <param name="check">产品测试入口提供的断言。</param>
    /// <param name="fields">当前模式应可见且可操作的输入控件名称。</param>
    private static void CheckLayout(Form dialog, Action<bool, string> check, params string[] fields)
    {
        dialog.PerformLayout();
        var visible = Descendants(dialog).Where(control => control.Visible).ToArray();
        var inputs = visible.Where(control => control is TextBox or ComboBox or CheckBox).ToArray();
        var names = inputs.Select(control => control.AccessibleName).ToArray();
        check(names.Order().SequenceEqual(fields.Order()), $"{dialog.Text} 显示的输入项异常：{string.Join("、", names)}。");
        check(inputs.All(input => input.Enabled && input.Width >= 4 * input.Font.Height), $"{dialog.Text} 存在不可编辑或过窄的输入项。");
        var clipped = visible.FirstOrDefault(control => !control.Parent!.ClientRectangle.Contains(control.Bounds));
        check(clipped is null, $"{dialog.Text} 的 {clipped?.AccessibleName ?? clipped?.Text} 超出父容器，控件 {clipped?.Bounds}，容器 {clipped?.Parent?.ClientRectangle}。");
        var accept = (Button)dialog.AcceptButton!;
        var cancel = (Button)dialog.CancelButton!;
        check(accept.Visible && cancel.Visible && accept.PointToScreen(Point.Empty).Y == cancel.PointToScreen(Point.Empty).Y,
            $"{dialog.Text} 的确认和取消按钮未同时显示在一行。");
    }

    /// <summary>按控件树递归枚举所有子控件，同时保留中间布局容器以检查裁剪。</summary>
    /// <param name="parent">当前容器。</param>
    /// <returns>每个后代控件恰好一次，不含容器本身。</returns>
    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
