namespace Demo.SqlParameters.Views;

partial class DemoForm
{
    private Panel actions;
    private Label fileLabel;
    private TextBox filePath;
    private Button selectFileButton;
    private Label orderLabel;
    private ComboBox orderId;
    private Label quantityLabel;
    private NumericUpDown minQuantity;
    private Label designLabel;
    private RadioButton queryData;
    private RadioButton sampleData;
    private Button designButton;
    private Button previewButton;
    private Button printButton;
    private Button silentPrintButton;
    private Label printHint;
    private Label statusLabel;

    /// <summary>通过标准窗体设计器维护查询条件、报表操作和各按钮的具名事件。</summary>
    private void InitializeComponent()
    {
        actions = new Panel();
        fileLabel = new Label();
        filePath = new TextBox();
        selectFileButton = new Button();
        orderLabel = new Label();
        orderId = new ComboBox();
        quantityLabel = new Label();
        minQuantity = new NumericUpDown();
        designLabel = new Label();
        queryData = new RadioButton();
        sampleData = new RadioButton();
        designButton = new Button();
        previewButton = new Button();
        printButton = new Button();
        silentPrintButton = new Button();
        printHint = new Label();
        statusLabel = new Label();
        actions.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)minQuantity).BeginInit();
        SuspendLayout();
        // actions
        actions.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        actions.Controls.Add(fileLabel);
        actions.Controls.Add(filePath);
        actions.Controls.Add(selectFileButton);
        actions.Controls.Add(orderLabel);
        actions.Controls.Add(orderId);
        actions.Controls.Add(quantityLabel);
        actions.Controls.Add(minQuantity);
        actions.Controls.Add(designLabel);
        actions.Controls.Add(queryData);
        actions.Controls.Add(sampleData);
        actions.Controls.Add(designButton);
        actions.Controls.Add(previewButton);
        actions.Controls.Add(printButton);
        actions.Controls.Add(silentPrintButton);
        actions.Location = new Point(24, 20);
        actions.Name = "actions";
        actions.Size = new Size(576, 244);
        actions.TabIndex = 0;
        // fileLabel
        fileLabel.AutoSize = true;
        fileLabel.Location = new Point(0, 0);
        fileLabel.Name = "fileLabel";
        fileLabel.Text = "订单报表（仅选择可信的 SQL 模板）      SQLite 文件：程序目录下的 sales.db（只读）";
        // filePath
        filePath.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        filePath.Location = new Point(0, 29);
        filePath.Name = "filePath";
        filePath.ReadOnly = true;
        filePath.Size = new Size(452, 23);
        filePath.TabStop = false;
        // selectFileButton
        selectFileButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        selectFileButton.Location = new Point(464, 24);
        selectFileButton.Name = "selectFileButton";
        selectFileButton.Size = new Size(112, 32);
        selectFileButton.TabIndex = 0;
        selectFileButton.Text = "选择文件…";
        selectFileButton.Click += SelectFileButton_Click;
        // orderLabel
        orderLabel.AutoSize = true;
        orderLabel.Location = new Point(0, 76);
        orderLabel.Name = "orderLabel";
        orderLabel.Text = "订单号    OrderId → @OrderId";
        // orderId
        orderId.DropDownStyle = ComboBoxStyle.DropDownList;
        orderId.Location = new Point(0, 101);
        orderId.Name = "orderId";
        orderId.Size = new Size(282, 25);
        orderId.TabIndex = 1;
        // quantityLabel
        quantityLabel.AutoSize = true;
        quantityLabel.Location = new Point(294, 76);
        quantityLabel.Name = "quantityLabel";
        quantityLabel.Text = "最少数量（件）    MinQuantity → @MinQuantity";
        // minQuantity
        minQuantity.Location = new Point(294, 102);
        minQuantity.Minimum = 1;
        minQuantity.Name = "minQuantity";
        minQuantity.Size = new Size(282, 23);
        minQuantity.TabIndex = 2;
        minQuantity.Value = 1;
        // designLabel
        designLabel.AutoSize = true;
        designLabel.Location = new Point(0, 154);
        designLabel.Name = "designLabel";
        designLabel.Text = "设计数据";
        // queryData
        queryData.AutoSize = true;
        queryData.Checked = true;
        queryData.Location = new Point(82, 152);
        queryData.Name = "queryData";
        queryData.TabIndex = 3;
        queryData.TabStop = true;
        queryData.Text = "按参数执行 SQL（每表前 200 行）";
        // sampleData
        sampleData.AutoSize = true;
        sampleData.Location = new Point(328, 152);
        sampleData.Name = "sampleData";
        sampleData.TabIndex = 4;
        sampleData.Text = "注入模拟数据集（不连接数据库）";
        // designButton
        designButton.Location = new Point(0, 200);
        designButton.Name = "designButton";
        designButton.Size = new Size(135, 40);
        designButton.TabIndex = 5;
        designButton.Text = "设计";
        designButton.Click += DesignButton_Click;
        // previewButton
        previewButton.Location = new Point(147, 200);
        previewButton.Name = "previewButton";
        previewButton.Size = new Size(135, 40);
        previewButton.TabIndex = 6;
        previewButton.Text = "预览";
        previewButton.Click += PreviewButton_Click;
        // printButton
        printButton.Location = new Point(294, 200);
        printButton.Name = "printButton";
        printButton.Size = new Size(135, 40);
        printButton.TabIndex = 7;
        printButton.Text = "打印…";
        printButton.Click += PrintButton_Click;
        // silentPrintButton
        silentPrintButton.Location = new Point(441, 200);
        silentPrintButton.Name = "silentPrintButton";
        silentPrintButton.Size = new Size(135, 40);
        silentPrintButton.TabIndex = 8;
        silentPrintButton.Text = "静默打印";
        silentPrintButton.Click += SilentPrintButton_Click;
        // printHint
        printHint.AutoSize = true;
        printHint.ForeColor = Color.FromArgb(82, 97, 113);
        printHint.Location = new Point(24, 276);
        printHint.Name = "printHint";
        printHint.Text = "设计时按 F5 查看样本。预览和打印始终执行模板 SQL。静默打印优先使用报表默认打印机。";
        // statusLabel
        statusLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        statusLabel.AutoEllipsis = true;
        statusLabel.Location = new Point(24, 305);
        statusLabel.Name = "statusLabel";
        statusLabel.Size = new Size(576, 50);
        statusLabel.Text = "示例模板的查询条件    WHERE OrderId = @OrderId AND Quantity >= @MinQuantity";
        // DemoForm
        AutoScaleDimensions = new SizeF(7F, 17F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(624, 363);
        Controls.Add(actions);
        Controls.Add(printHint);
        Controls.Add(statusLabel);
        MinimumSize = new Size(640, 402);
        Name = "DemoForm";
        StartPosition = FormStartPosition.CenterScreen;
        Text = "ArtsReport · 模拟数据集与 SQL 参数设计";
        actions.ResumeLayout(false);
        actions.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)minQuantity).EndInit();
        ResumeLayout(false);
        PerformLayout();
    }
}
