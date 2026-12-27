using ArtsReport.Core;
using ArtsReport.Desktop.Shared.Preview;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.WinForms.Views;

/// <summary>为当前预览收集导出或旧纸定位设置。确认前不创建文件、不向设备提交作业。</summary>
internal sealed class PreviewSettingsDialog : Form
{
    private readonly TableLayoutPanel _fields = new()
    {
        AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top, Padding = new(14),
    };
    private readonly Button _accept = new() { AutoSize = true };

    /// <summary>创建在所属预览窗口居中的模态设置页。</summary>
    private PreviewSettingsDialog(string title, string action)
    {
        Text = title;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        _accept.Text = action;
        Button cancel = new() { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
        FlowLayoutPanel buttons = new() { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new(8) };
        buttons.Controls.AddRange([cancel, _accept]);
        Controls.AddRange([_fields, buttons]);
        AcceptButton = _accept;
        CancelButton = cancel;
    }

    /// <summary>添加一行带说明的输入控件。</summary>
    private T Add<T>(string label, T input) where T : Control
    {
        int row = _fields.RowCount++;
        _fields.Controls.Add(new Label { Text = label, Anchor = AnchorStyles.Left, AutoSize = true }, 0, row);
        input.Width = 310;
        input.AccessibleName = label;
        _fields.Controls.Add(input, 1, row);
        return input;
    }

    /// <summary>输入无效时保留草稿，方便直接修正。</summary>
    private void ValidateOnAccept(Action validate)
    {
        _accept.Click += (_, _) =>
        {
            try { validate(); DialogResult = DialogResult.OK; }
            catch (Exception error) when (error is FormatException or ArgumentException)
            {
                MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
    }

    /// <summary>选择格式和工作表设置，随后使用系统保存窗口确认文件和覆盖操作。</summary>
    internal static string? PickExportPath(Form owner, PreviewExportOptions options, bool continuation)
    {
        using PreviewSettingsDialog dialog = new("导出当前预览", "选择文件…");
        ComboBox format = dialog.Add("文件格式", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
        // 首次显示前尚未创建数据绑定上下文，直接填充固定格式列表以便立即计算可见设置。
        format.Items.AddRange(PreviewExportOptions.Formats.Cast<object>().ToArray());
        format.SelectedItem = options.Format;
        TextBox rows = dialog.Add("冻结行数", new TextBox { Text = options.FrozenRows });
        TextBox columns = dialog.Add("冻结列数", new TextBox { Text = options.FrozenColumns });
        TextBox sheets = dialog.Add("逐表冻结", new TextBox
        {
            Text = options.SheetOverrides, Multiline = true, Height = 68, ScrollBars = ScrollBars.Vertical,
            PlaceholderText = "每行填写表号,行数,列数，例如 1,2,0。\r\n行列留空采用默认值。",
        });
        CheckBox fit = dialog.Add("打印缩放", new CheckBox { Text = "每页缩放到一张纸", Checked = options.FitToPage });
        CheckBox padding = dialog.Add("单元格留白", new CheckBox { Text = "保留留白快照和底层数据", Checked = options.CellPaddingOverlay });
        CheckBox rich = dialog.Add("富文本", new CheckBox { Text = "转为文本框，不生成对应单元格值", Checked = options.RichTextAsDrawing });
        // 仅工作簿使用冻结设置，绘图及页面缩放开关只属于 XLSX。
        void ShowSettings()
        {
            var selected = (RenderFormat)format.SelectedItem!;
            foreach (Control control in dialog._fields.Controls)
            {
                int row = dialog._fields.GetRow(control);
                control.Visible = row == 0 || selected == RenderFormat.Xlsx || selected == RenderFormat.Ods && row <= 3;
            }
        }
        format.SelectedIndexChanged += (_, _) => ShowSettings();
        ShowSettings();
        dialog.ValidateOnAccept(() =>
        {
            options.Format = (RenderFormat)format.SelectedItem!;
            options.FrozenRows = rows.Text;
            options.FrozenColumns = columns.Text;
            options.SheetOverrides = sheets.Text;
            options.FitToPage = fit.Checked;
            options.CellPaddingOverlay = padding.Checked;
            options.RichTextAsDrawing = rich.Checked;
            _ = options.CreateOptions();
        });
        if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
        using SaveFileDialog picker = new()
        {
            DefaultExt = options.Extension, Filter = $"{options.Format} (*.{options.Extension})|*.{options.Extension}",
            FileName = continuation ? "报表-断打" : "报表", OverwritePrompt = true, RestoreDirectory = true,
        };
        return picker.ShowDialog(owner) == DialogResult.OK ? picker.FileName : null;
    }

    /// <summary>按行或按毫米填写纸面起点。确认只请求新预览，仍需单独确认打印。</summary>
    internal static PrintContinuation? ReadContinuation(Form owner, ContinuationDraft draft)
    {
        using PreviewSettingsDialog dialog = new("断打设置", "预览新增");
        TextBox printed = dialog.Add("已印记录数", new TextBox { Text = draft.PrintedRows });
        dialog.Add("记录范围", new Label { Text = "全量数据跳过已印记录。仅传新增时填 0。", AutoSize = true });
        ComboBox mode = dialog.Add("定位方式", new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Items = { "按纸面行号", "按距纸顶距离" }, SelectedIndex = draft.PositionMode,
        });
        TextBox row = dialog.Add("起始行号", new TextBox { Text = draft.StartRow, PlaceholderText = "从 1 开始" });
        TextBox first = dialog.Add("首行距纸顶 (mm)", new TextBox { Text = draft.FirstRowTop });
        TextBox height = dialog.Add("行距 (mm)", new TextBox { Text = draft.RowHeight });
        TextBox top = dialog.Add("起点距纸顶 (mm)", new TextBox { Text = draft.StartTop });
        void UpdateMode()
        {
            row.Enabled = first.Enabled = height.Enabled = mode.SelectedIndex == 0;
            top.Enabled = mode.SelectedIndex == 1;
        }
        mode.SelectedIndexChanged += (_, _) => UpdateMode();
        UpdateMode();
        PrintContinuation? result = null;
        dialog.ValidateOnAccept(() =>
        {
            draft.PrintedRows = printed.Text;
            draft.PositionMode = mode.SelectedIndex;
            draft.StartRow = row.Text;
            draft.FirstRowTop = first.Text;
            draft.RowHeight = height.Text;
            draft.StartTop = top.Text;
            result = draft.Read();
        });
        return dialog.ShowDialog(owner) == DialogResult.OK ? result : null;
    }
}
