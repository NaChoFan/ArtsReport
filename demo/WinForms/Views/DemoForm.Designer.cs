#nullable enable

namespace Demo.WinForms.Views;

/// <summary>
/// WinForms 交互式 API 演示台窗体设计器布局定义（纯静态控件树，不含业务逻辑）。
/// </summary>
partial class DemoForm
{
    private System.ComponentModel.IContainer? components;
    private Panel headerPanel = null!;
    private Label headerTitleLabel = null!;
    private Label headerSubLabel = null!;
    private Label catalogCountLabel = null!;
    private SplitContainer mainSplit = null!;
    private Panel navPanel = null!;
    private Label searchLabel = null!;
    private TextBox searchBox = null!;
    private Label categoryLabel = null!;
    private ComboBox categoryCombo = null!;
    private ListBox exampleListBox = null!;
    private TableLayoutPanel detailLayout = null!;
    private Panel overviewPanel = null!;
    private Label selectedCategoryLabel = null!;
    private Label selectedTitleLabel = null!;
    private Button runButton = null!;
    private Button resetParamsButton = null!;
    private TextBox apiSignatureBox = null!;
    private TableLayoutPanel qaTable = null!;
    private GroupBox summaryGroup = null!;
    private Label summaryLabel = null!;
    private GroupBox effectGroup = null!;
    private Label effectLabel = null!;
    private GroupBox paramsGroup = null!;
    private DataGridView paramsGrid = null!;
    private Label noParamsLabel = null!;
    private Panel statusPanel = null!;
    private Label statusBadgeLabel = null!;
    private Label statusMessageLabel = null!;
    private Button openFileButton = null!;
    private Button openFolderButton = null!;
    private TabControl bottomTabs = null!;
    private TabPage sourceTab = null!;
    private Panel sourceHeaderPanel = null!;
    private Label sourceFileLabel = null!;
    private Button copySourceButton = null!;
    private RichTextBox sourceBox = null!;
    private TabPage resultTab = null!;
    private TextBox resultBox = null!;

    /// <summary>
    /// 释放设计器托管资源。
    /// </summary>
    /// <param name="disposing">是否释放托管资源。</param>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            components?.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// 初始化窗体静态控件树、布局停靠关系与事件绑定。
    /// </summary>
    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();

        headerPanel = new Panel();
        headerTitleLabel = new Label();
        headerSubLabel = new Label();
        catalogCountLabel = new Label();
        mainSplit = new SplitContainer();
        navPanel = new Panel();
        searchLabel = new Label();
        searchBox = new TextBox();
        categoryLabel = new Label();
        categoryCombo = new ComboBox();
        exampleListBox = new ListBox();
        detailLayout = new TableLayoutPanel();
        overviewPanel = new Panel();
        selectedCategoryLabel = new Label();
        selectedTitleLabel = new Label();
        runButton = new Button();
        resetParamsButton = new Button();
        apiSignatureBox = new TextBox();
        qaTable = new TableLayoutPanel();
        summaryGroup = new GroupBox();
        summaryLabel = new Label();
        effectGroup = new GroupBox();
        effectLabel = new Label();
        paramsGroup = new GroupBox();
        paramsGrid = new DataGridView();
        noParamsLabel = new Label();
        statusPanel = new Panel();
        statusBadgeLabel = new Label();
        statusMessageLabel = new Label();
        openFileButton = new Button();
        openFolderButton = new Button();
        bottomTabs = new TabControl();
        sourceTab = new TabPage();
        sourceHeaderPanel = new Panel();
        sourceFileLabel = new Label();
        copySourceButton = new Button();
        sourceBox = new RichTextBox();
        resultTab = new TabPage();
        resultBox = new TextBox();

        ((System.ComponentModel.ISupportInitialize)mainSplit).BeginInit();
        ((System.ComponentModel.ISupportInitialize)paramsGrid).BeginInit();
        mainSplit.Panel1.SuspendLayout();
        mainSplit.Panel2.SuspendLayout();
        mainSplit.SuspendLayout();
        headerPanel.SuspendLayout();
        navPanel.SuspendLayout();
        detailLayout.SuspendLayout();
        overviewPanel.SuspendLayout();
        qaTable.SuspendLayout();
        summaryGroup.SuspendLayout();
        effectGroup.SuspendLayout();
        paramsGroup.SuspendLayout();
        statusPanel.SuspendLayout();
        bottomTabs.SuspendLayout();
        sourceTab.SuspendLayout();
        sourceHeaderPanel.SuspendLayout();
        resultTab.SuspendLayout();
        SuspendLayout();

        // 顶部栏
        headerPanel.Dock = DockStyle.Top;
        headerPanel.Height = 56;
        headerPanel.BackColor = Color.White;
        headerPanel.Padding = new Padding(16, 10, 16, 8);

        headerTitleLabel.AutoSize = true;
        headerTitleLabel.Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold);
        headerTitleLabel.ForeColor = Color.FromArgb(21, 34, 51);
        headerTitleLabel.Location = new Point(16, 10);
        headerTitleLabel.Text = "ArtsReport · WinForms 交互式 API 演示台";

        headerSubLabel.AutoSize = true;
        headerSubLabel.Font = new Font("Microsoft YaHei UI", 8.5F);
        headerSubLabel.ForeColor = Color.FromArgb(82, 103, 125);
        headerSubLabel.Location = new Point(18, 35);
        headerSubLabel.Text = "点击左侧场景先看用途、参数说明与真实编译源码，再点击“运行示例”体验效果（设计器需 WebView2 Runtime）";

        catalogCountLabel.AutoSize = true;
        catalogCountLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        catalogCountLabel.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        catalogCountLabel.ForeColor = Color.FromArgb(15, 109, 130);
        catalogCountLabel.Location = new Point(980, 18);
        catalogCountLabel.Text = "正在加载示例…";

        headerPanel.Controls.Add(headerTitleLabel);
        headerPanel.Controls.Add(headerSubLabel);
        headerPanel.Controls.Add(catalogCountLabel);

        // 主双栏
        mainSplit.Dock = DockStyle.Fill;
        mainSplit.SplitterDistance = 320;
        mainSplit.FixedPanel = FixedPanel.Panel1;
        mainSplit.BackColor = Color.FromArgb(220, 228, 238);

        // 左侧导航栏
        navPanel.Dock = DockStyle.Fill;
        navPanel.BackColor = Color.White;
        navPanel.Padding = new Padding(12);

        searchLabel.Dock = DockStyle.Top;
        searchLabel.Height = 20;
        searchLabel.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
        searchLabel.ForeColor = Color.FromArgb(71, 93, 115);
        searchLabel.Text = "关键词搜索";

        searchBox.Dock = DockStyle.Top;
        searchBox.PlaceholderText = "搜索方法、API、格式或关键词…";
        searchBox.TextChanged += FilterCriteriaChanged;

        categoryLabel.Dock = DockStyle.Top;
        categoryLabel.Height = 26;
        categoryLabel.Padding = new Padding(0, 8, 0, 0);
        categoryLabel.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
        categoryLabel.ForeColor = Color.FromArgb(71, 93, 115);
        categoryLabel.Text = "按业务分类筛选";

        categoryCombo.Dock = DockStyle.Top;
        categoryCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        categoryCombo.SelectedIndexChanged += FilterCriteriaChanged;

        exampleListBox.Dock = DockStyle.Fill;
        exampleListBox.BorderStyle = BorderStyle.FixedSingle;
        exampleListBox.IntegralHeight = false;
        exampleListBox.Font = new Font("Microsoft YaHei UI", 9F);
        exampleListBox.SelectedIndexChanged += ExampleSelectionChanged;

        navPanel.Controls.Add(exampleListBox);
        navPanel.Controls.Add(categoryCombo);
        navPanel.Controls.Add(categoryLabel);
        navPanel.Controls.Add(searchBox);
        navPanel.Controls.Add(searchLabel);
        mainSplit.Panel1.Controls.Add(navPanel);

        // 右侧主详情区
        detailLayout.Dock = DockStyle.Fill;
        detailLayout.BackColor = Color.FromArgb(243, 246, 250);
        detailLayout.Padding = new Padding(14);
        detailLayout.ColumnCount = 1;
        detailLayout.RowCount = 4;
        detailLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 210F));
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 165F));
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        // 卡片 1：方法概览
        overviewPanel.Dock = DockStyle.Fill;
        overviewPanel.BackColor = Color.White;
        overviewPanel.Padding = new Padding(14, 10, 14, 10);
        overviewPanel.Margin = new Padding(0, 0, 0, 10);

        selectedCategoryLabel.AutoSize = true;
        selectedCategoryLabel.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
        selectedCategoryLabel.ForeColor = Color.FromArgb(15, 109, 130);
        selectedCategoryLabel.Location = new Point(14, 10);
        selectedCategoryLabel.Text = "分类";

        selectedTitleLabel.AutoSize = true;
        selectedTitleLabel.Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold);
        selectedTitleLabel.ForeColor = Color.FromArgb(21, 34, 51);
        selectedTitleLabel.Location = new Point(14, 28);
        selectedTitleLabel.Text = "请选择一个报表示例";

        runButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        runButton.BackColor = Color.FromArgb(15, 109, 130);
        runButton.ForeColor = Color.White;
        runButton.FlatStyle = FlatStyle.Flat;
        runButton.FlatAppearance.BorderSize = 0;
        runButton.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
        runButton.Size = new Size(112, 34);
        runButton.Location = new Point(780, 14);
        runButton.Text = "运行示例";
        runButton.Click += RunButton_Click;

        resetParamsButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        resetParamsButton.BackColor = Color.FromArgb(244, 247, 251);
        resetParamsButton.ForeColor = Color.FromArgb(27, 46, 68);
        resetParamsButton.FlatStyle = FlatStyle.Flat;
        resetParamsButton.Font = new Font("Microsoft YaHei UI", 9F);
        resetParamsButton.Size = new Size(108, 34);
        resetParamsButton.Location = new Point(664, 14);
        resetParamsButton.Text = "恢复默认参数";
        resetParamsButton.Click += ResetParamsButton_Click;

        apiSignatureBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        apiSignatureBox.Location = new Point(14, 62);
        apiSignatureBox.Size = new Size(878, 25);
        apiSignatureBox.ReadOnly = true;
        apiSignatureBox.BackColor = Color.FromArgb(245, 248, 252);
        apiSignatureBox.ForeColor = Color.FromArgb(22, 58, 82);
        apiSignatureBox.Font = new Font("Consolas", 9.5F);
        apiSignatureBox.BorderStyle = BorderStyle.FixedSingle;

        qaTable.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        qaTable.Location = new Point(14, 94);
        qaTable.Size = new Size(878, 96);
        qaTable.ColumnCount = 2;
        qaTable.RowCount = 1;
        qaTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        qaTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        qaTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        summaryGroup.Dock = DockStyle.Fill;
        summaryGroup.Text = "这个方法是干啥的？";
        summaryGroup.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
        summaryGroup.ForeColor = Color.FromArgb(71, 93, 115);
        summaryLabel.Dock = DockStyle.Fill;
        summaryLabel.Font = new Font("Microsoft YaHei UI", 9F);
        summaryLabel.ForeColor = Color.FromArgb(30, 47, 66);
        summaryLabel.Padding = new Padding(6, 4, 6, 4);
        summaryGroup.Controls.Add(summaryLabel);

        effectGroup.Dock = DockStyle.Fill;
        effectGroup.Text = "调用后会有什么效果？";
        effectGroup.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
        effectGroup.ForeColor = Color.FromArgb(19, 111, 91);
        effectLabel.Dock = DockStyle.Fill;
        effectLabel.Font = new Font("Microsoft YaHei UI", 9F);
        effectLabel.ForeColor = Color.FromArgb(21, 77, 65);
        effectLabel.Padding = new Padding(6, 4, 6, 4);
        effectGroup.Controls.Add(effectLabel);

        qaTable.Controls.Add(summaryGroup, 0, 0);
        qaTable.Controls.Add(effectGroup, 1, 0);

        overviewPanel.Controls.Add(selectedCategoryLabel);
        overviewPanel.Controls.Add(selectedTitleLabel);
        overviewPanel.Controls.Add(resetParamsButton);
        overviewPanel.Controls.Add(runButton);
        overviewPanel.Controls.Add(apiSignatureBox);
        overviewPanel.Controls.Add(qaTable);

        // 卡片 2：参数表与在线试调
        paramsGroup.Dock = DockStyle.Fill;
        paramsGroup.BackColor = Color.White;
        paramsGroup.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        paramsGroup.ForeColor = Color.FromArgb(21, 34, 51);
        paramsGroup.Text = "输入参数说明与在线试调（直接修改“当前试调值”列后点击“运行示例”）";
        paramsGroup.Padding = new Padding(10, 6, 10, 8);
        paramsGroup.Margin = new Padding(0, 0, 0, 10);

        paramsGrid.Dock = DockStyle.Fill;
        paramsGrid.AllowUserToAddRows = false;
        paramsGrid.AllowUserToDeleteRows = false;
        paramsGrid.AllowUserToResizeRows = false;
        paramsGrid.RowHeadersVisible = false;
        paramsGrid.BackgroundColor = Color.White;
        paramsGrid.BorderStyle = BorderStyle.FixedSingle;
        paramsGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        paramsGrid.Font = new Font("Microsoft YaHei UI", 9F);
        paramsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ParamName", HeaderText = "参数名", ReadOnly = true, FillWeight = 16 });
        paramsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ParamType", HeaderText = "C# 类型", ReadOnly = true, FillWeight = 12 });
        paramsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ParamRequired", HeaderText = "必填", ReadOnly = true, FillWeight = 8 });
        paramsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ParamDesc", HeaderText = "用途与取值约束", ReadOnly = true, FillWeight = 38 });
        paramsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ParamValue", HeaderText = "当前试调值（可编辑）", ReadOnly = false, FillWeight = 26 });

        noParamsLabel.Dock = DockStyle.Fill;
        noParamsLabel.Font = new Font("Microsoft YaHei UI", 9F);
        noParamsLabel.ForeColor = Color.FromArgb(82, 103, 125);
        noParamsLabel.TextAlign = ContentAlignment.MiddleLeft;
        noParamsLabel.Padding = new Padding(8, 0, 8, 0);
        noParamsLabel.Text = "该方法无需额外业务输入参数（仅接收可选 CancellationToken），点击上方“运行示例”即可直接执行。";
        noParamsLabel.Visible = false;

        paramsGroup.Controls.Add(paramsGrid);
        paramsGroup.Controls.Add(noParamsLabel);

        // 状态与产物操作栏
        statusPanel.Dock = DockStyle.Fill;
        statusPanel.BackColor = Color.White;
        statusPanel.Padding = new Padding(10, 6, 10, 6);
        statusPanel.Margin = new Padding(0, 0, 0, 10);

        statusBadgeLabel.AutoSize = true;
        statusBadgeLabel.BackColor = Color.FromArgb(230, 244, 247);
        statusBadgeLabel.ForeColor = Color.FromArgb(15, 109, 130);
        statusBadgeLabel.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
        statusBadgeLabel.Padding = new Padding(8, 3, 8, 3);
        statusBadgeLabel.Location = new Point(10, 10);
        statusBadgeLabel.Text = "待运行";

        statusMessageLabel.AutoSize = true;
        statusMessageLabel.Font = new Font("Microsoft YaHei UI", 9F);
        statusMessageLabel.ForeColor = Color.FromArgb(30, 47, 66);
        statusMessageLabel.Location = new Point(92, 13);
        statusMessageLabel.Text = "就绪。";

        openFolderButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        openFolderButton.Size = new Size(104, 28);
        openFolderButton.Location = new Point(788, 8);
        openFolderButton.Text = "打开所在目录";
        openFolderButton.Visible = false;
        openFolderButton.Click += OpenFolderButton_Click;

        openFileButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        openFileButton.Size = new Size(104, 28);
        openFileButton.Location = new Point(678, 8);
        openFileButton.Text = "打开生成文件";
        openFileButton.Visible = false;
        openFileButton.Click += OpenFileButton_Click;

        statusPanel.Controls.Add(statusBadgeLabel);
        statusPanel.Controls.Add(statusMessageLabel);
        statusPanel.Controls.Add(openFileButton);
        statusPanel.Controls.Add(openFolderButton);

        // 底部双页签：源码 + 运行结果
        bottomTabs.Dock = DockStyle.Fill;
        bottomTabs.Font = new Font("Microsoft YaHei UI", 9F);

        sourceTab.Text = "可直接复制的真实 C# 源码";
        sourceTab.BackColor = Color.White;
        sourceTab.Padding = new Padding(8);

        sourceHeaderPanel.Dock = DockStyle.Top;
        sourceHeaderPanel.Height = 36;

        sourceFileLabel.AutoSize = true;
        sourceFileLabel.Font = new Font("Microsoft YaHei UI", 8.5F);
        sourceFileLabel.ForeColor = Color.FromArgb(82, 103, 125);
        sourceFileLabel.Location = new Point(4, 10);
        sourceFileLabel.Text = "—";

        copySourceButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        copySourceButton.Size = new Size(112, 28);
        copySourceButton.Location = new Point(760, 4);
        copySourceButton.Text = "一键复制源码";
        copySourceButton.Click += CopySourceButton_Click;

        sourceHeaderPanel.Controls.Add(sourceFileLabel);
        sourceHeaderPanel.Controls.Add(copySourceButton);

        sourceBox.Dock = DockStyle.Fill;
        sourceBox.ReadOnly = true;
        sourceBox.WordWrap = false;
        sourceBox.BackColor = Color.FromArgb(15, 23, 42);
        sourceBox.ForeColor = Color.FromArgb(226, 232, 240);
        sourceBox.Font = new Font("Consolas", 10F);
        sourceBox.BorderStyle = BorderStyle.None;

        sourceTab.Controls.Add(sourceBox);
        sourceTab.Controls.Add(sourceHeaderPanel);

        resultTab.Text = "运行结果与产物详情";
        resultTab.BackColor = Color.White;
        resultTab.Padding = new Padding(8);

        resultBox.Dock = DockStyle.Fill;
        resultBox.Multiline = true;
        resultBox.ReadOnly = true;
        resultBox.ScrollBars = ScrollBars.Both;
        resultBox.Font = new Font("Consolas", 10F);
        resultBox.BackColor = Color.FromArgb(248, 250, 253);
        resultBox.ForeColor = Color.FromArgb(21, 34, 51);

        resultTab.Controls.Add(resultBox);

        bottomTabs.TabPages.Add(sourceTab);
        bottomTabs.TabPages.Add(resultTab);

        detailLayout.Controls.Add(overviewPanel, 0, 0);
        detailLayout.Controls.Add(paramsGroup, 0, 1);
        detailLayout.Controls.Add(statusPanel, 0, 2);
        detailLayout.Controls.Add(bottomTabs, 0, 3);
        mainSplit.Panel2.Controls.Add(detailLayout);

        Controls.Add(mainSplit);
        Controls.Add(headerPanel);

        ClientSize = new Size(1260, 820);
        MinimumSize = new Size(980, 640);
        StartPosition = FormStartPosition.CenterScreen;
        Text = "ArtsReport · WinForms 交互式 API 演示台";

        mainSplit.Panel1.ResumeLayout(false);
        mainSplit.Panel2.ResumeLayout(false);
        ((System.ComponentModel.ISupportInitialize)mainSplit).EndInit();
        ((System.ComponentModel.ISupportInitialize)paramsGrid).EndInit();
        mainSplit.ResumeLayout(false);
        headerPanel.ResumeLayout(false);
        headerPanel.PerformLayout();
        navPanel.ResumeLayout(false);
        navPanel.PerformLayout();
        detailLayout.ResumeLayout(false);
        overviewPanel.ResumeLayout(false);
        overviewPanel.PerformLayout();
        qaTable.ResumeLayout(false);
        summaryGroup.ResumeLayout(false);
        effectGroup.ResumeLayout(false);
        paramsGroup.ResumeLayout(false);
        statusPanel.ResumeLayout(false);
        statusPanel.PerformLayout();
        bottomTabs.ResumeLayout(false);
        sourceTab.ResumeLayout(false);
        sourceHeaderPanel.ResumeLayout(false);
        sourceHeaderPanel.PerformLayout();
        resultTab.ResumeLayout(false);
        resultTab.PerformLayout();
        ResumeLayout(false);
    }
}
