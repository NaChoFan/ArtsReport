using ArtsReport.Core;
using ArtsReport.Desktop.Shared.Preview;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.WinForms.Views;

/// <summary>为当前预览收集导出或旧纸定位设置。确认前不创建文件、不向设备提交作业。</summary>
internal sealed partial class PreviewSettingsDialog : Form
{
    private PrintContinuation? _continuation;

    /// <summary>共用按内容测量的窗口和操作栏，每次只显示一组设置。</summary>
    private PreviewSettingsDialog()
    {
        InitializeComponent();
        if (WindowIconProvider.DefaultIcon is { } icon) Icon = icon;
    }

    /// <summary>展开更多字段后仅在必要时移动窗口，避免操作栏落到当前屏幕的任务栏下方。</summary>
    /// <param name="e">系统提供的尺寸变化事件。</param>
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (!Visible) return;

        var area = Screen.FromControl(this).WorkingArea;
        if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
        if (Right > area.Right) Left = Math.Max(area.Left, area.Right - Width);
    }

    /// <summary>仅在当前选项校验通过后关闭窗口，输入无效时保留草稿。</summary>
    /// <param name="validate">将可编辑文本交给对应的设置模型校验。</param>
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

    /// <summary>选择导出设置，再由系统保存窗口确认文件名和覆盖操作。</summary>
    /// <param name="owner">正在显示当前页集的预览窗口。</param>
    /// <param name="options">当前窗口保留的导出选项。</param>
    /// <param name="continuation">断打时在建议文件名中标明范围。</param>
    /// <returns>确认的文件路径，取消任一窗口时返回空。</returns>
    internal static string? PickExportPath(Form owner, PreviewExportOptions options, bool continuation)
    {
        using var dialog = CreateExport(options);
        if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
        using SaveFileDialog picker = new()
        {
            DefaultExt = options.Extension, Filter = $"{options.Format} (*.{options.Extension})|*.{options.Extension}",
            FileName = continuation ? "报表-断打" : "报表", OverwritePrompt = true, RestoreDirectory = true,
        };
        return picker.ShowDialog(owner) == DialogResult.OK ? picker.FileName : null;
    }

    /// <summary>加载导出设置，按格式切换可见字段，保留切换前输入的工作表参数。</summary>
    /// <param name="options">当前预览的导出设置，确认时接收控件值。</param>
    /// <returns>由调用方负责显示和释放的设置窗口。</returns>
    internal static PreviewSettingsDialog CreateExport(PreviewExportOptions options)
    {
        var dialog = new PreviewSettingsDialog { Text = "导出当前预览" };
        dialog._accept.Text = "选择文件…";
        dialog._continuationFields.Visible = false;
        dialog._rows.Text = options.FrozenRows;
        dialog._columns.Text = options.FrozenColumns;
        dialog._sheets.Text = options.SheetOverrides;
        dialog._fit.Checked = options.FitToPage;
        dialog._padding.Checked = options.CellPaddingOverlay;
        dialog._rich.Checked = options.RichTextAsDrawing;
        dialog._format.Items.AddRange(PreviewExportOptions.Formats.Cast<object>().ToArray());
        dialog._format.SelectedIndexChanged += (_, _) => dialog.ShowFormatFields();
        dialog._format.SelectedItem = options.Format;
        dialog.ValidateOnAccept(() =>
        {
            options.Format = (RenderFormat)dialog._format.SelectedItem!;
            options.FrozenRows = dialog._rows.Text;
            options.FrozenColumns = dialog._columns.Text;
            options.SheetOverrides = dialog._sheets.Text;
            options.FitToPage = dialog._fit.Checked;
            options.CellPaddingOverlay = dialog._padding.Checked;
            options.RichTextAsDrawing = dialog._rich.Checked;
            _ = options.CreateOptions();
        });
        return dialog;
    }

    /// <summary>冻结设置对两种工作簿开放，绘图及打印缩放仅对 XLSX 开放。</summary>
    private void ShowFormatFields()
    {
        var format = (RenderFormat)_format.SelectedItem!;
        bool workbook = format is RenderFormat.Xlsx or RenderFormat.Ods;
        _exportFields.SuspendLayout();
        _rowsLabel.Visible = _rows.Visible = workbook;
        _columnsLabel.Visible = _columns.Visible = workbook;
        _sheetsLabel.Visible = _sheets.Visible = workbook;
        _fitLabel.Visible = _fit.Visible = format == RenderFormat.Xlsx;
        _paddingLabel.Visible = _padding.Visible = format == RenderFormat.Xlsx;
        _richLabel.Visible = _rich.Visible = format == RenderFormat.Xlsx;
        _exportFields.ResumeLayout(true);
    }

    /// <summary>按行或按毫米填写纸面起点。确认只请求新预览，仍需单独确认打印。</summary>
    /// <param name="owner">发起断打的预览窗口。</param>
    /// <param name="draft">从当前整单或上次断打设置建立的独立草稿。</param>
    /// <returns>通过校验的本次定位设置，取消时返回空。</returns>
    internal static PrintContinuation? ReadContinuation(Form owner, ContinuationDraft draft)
    {
        using var dialog = CreateContinuation(draft);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog._continuation : null;
    }

    /// <summary>将本次断打草稿绑定到窗口，确认时由草稿按当前定位方式解析。</summary>
    /// <param name="draft">已印记录数及纸面位置的初始值，确认前不回写。</param>
    /// <returns>由调用方负责显示和释放的设置窗口。</returns>
    internal static PreviewSettingsDialog CreateContinuation(ContinuationDraft draft)
    {
        var dialog = new PreviewSettingsDialog { Text = "断打设置" };
        dialog._exportFields.Visible = false;
        dialog._printed.Text = draft.PrintedRows;
        dialog._row.Text = draft.StartRow;
        dialog._first.Text = draft.FirstRowTop;
        dialog._height.Text = draft.RowHeight;
        dialog._top.Text = draft.StartTop;
        dialog._mode.SelectedIndexChanged += (_, _) => dialog.ShowPositionFields();
        dialog._mode.SelectedIndex = draft.PositionMode;
        dialog.ValidateOnAccept(() =>
        {
            draft.PrintedRows = dialog._printed.Text;
            draft.PositionMode = dialog._mode.SelectedIndex;
            draft.StartRow = dialog._row.Text;
            draft.FirstRowTop = dialog._first.Text;
            draft.RowHeight = dialog._height.Text;
            draft.StartTop = dialog._top.Text;
            dialog._continuation = draft.Read();
        });
        return dialog;
    }

    /// <summary>只显示当前定位方式需要的输入项。切回原方式时复用尚未确认的文本。</summary>
    private void ShowPositionFields()
    {
        bool byRow = _mode.SelectedIndex == 0;
        _continuationFields.SuspendLayout();
        _rowLabel.Visible = _row.Visible = byRow;
        _firstLabel.Visible = _first.Visible = byRow;
        _heightLabel.Visible = _height.Visible = byRow;
        _topLabel.Visible = _top.Visible = !byRow;
        _continuationFields.ResumeLayout(true);
    }
}
