namespace Demo.WinForms.Views;

partial class DemoForm
{
    private Label fileLabel;
    private TextBox filePath;
    private Button selectFileButton;
    private Panel actions;
    private Button designButton;
    private Button previewButton;
    private Button printButton;
    private Button silentPrintButton;
    private Label statusLabel;

    /// <summary>窗体布局和 Click 接线由 Visual Studio 窗体设计器维护。</summary>
    private void InitializeComponent()
    {
        fileLabel = new Label();
        filePath = new TextBox();
        selectFileButton = new Button();
        actions = new Panel();
        designButton = new Button();
        previewButton = new Button();
        printButton = new Button();
        silentPrintButton = new Button();
        statusLabel = new Label();
        actions.SuspendLayout();
        SuspendLayout();
        // fileLabel
        fileLabel.AutoSize = true;
        fileLabel.Location = new Point(20, 20);
        fileLabel.Name = "fileLabel";
        fileLabel.Text = "报表文件（输入新路径后点“设计”可新建）";
        // filePath
        filePath.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        filePath.Location = new Point(22, 47);
        filePath.Name = "filePath";
        filePath.Size = new Size(452, 23);
        filePath.TabIndex = 0;
        // selectFileButton
        selectFileButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        selectFileButton.Location = new Point(486, 43);
        selectFileButton.Name = "selectFileButton";
        selectFileButton.Size = new Size(112, 32);
        selectFileButton.TabIndex = 1;
        selectFileButton.Text = "选择文件…";
        selectFileButton.Click += SelectFileButton_Click;
        // actions
        actions.Controls.Add(designButton);
        actions.Controls.Add(previewButton);
        actions.Controls.Add(printButton);
        actions.Controls.Add(silentPrintButton);
        actions.Location = new Point(22, 96);
        actions.Name = "actions";
        actions.Size = new Size(576, 40);
        actions.TabIndex = 2;
        // designButton
        designButton.Location = new Point(0, 0);
        designButton.Name = "designButton";
        designButton.Size = new Size(135, 40);
        designButton.TabIndex = 0;
        designButton.Text = "设计";
        designButton.Click += DesignButton_Click;
        // previewButton
        previewButton.Location = new Point(147, 0);
        previewButton.Name = "previewButton";
        previewButton.Size = new Size(135, 40);
        previewButton.TabIndex = 1;
        previewButton.Text = "预览";
        previewButton.Click += PreviewButton_Click;
        // printButton
        printButton.Location = new Point(294, 0);
        printButton.Name = "printButton";
        printButton.Size = new Size(135, 40);
        printButton.TabIndex = 2;
        printButton.Text = "打印…";
        printButton.Click += PrintButton_Click;
        // silentPrintButton
        silentPrintButton.Location = new Point(441, 0);
        silentPrintButton.Name = "silentPrintButton";
        silentPrintButton.Size = new Size(135, 40);
        silentPrintButton.TabIndex = 3;
        silentPrintButton.Text = "静默打印";
        silentPrintButton.Click += SilentPrintButton_Click;
        // statusLabel
        statusLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        statusLabel.AutoEllipsis = true;
        statusLabel.ForeColor = SystemColors.GrayText;
        statusLabel.Location = new Point(22, 153);
        statusLabel.Name = "statusLabel";
        statusLabel.Size = new Size(576, 48);
        statusLabel.Text = "打印可选择打印机。静默打印优先使用报表指定的打印机，留空时使用系统默认打印机。";
        // DemoForm
        AutoScaleDimensions = new SizeF(7F, 17F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(620, 210);
        Controls.Add(fileLabel);
        Controls.Add(filePath);
        Controls.Add(selectFileButton);
        Controls.Add(actions);
        Controls.Add(statusLabel);
        MinimumSize = new Size(636, 249);
        Name = "DemoForm";
        StartPosition = FormStartPosition.CenterScreen;
        Text = "ArtsReport · WinForms";
        actions.ResumeLayout(false);
        ResumeLayout(false);
        PerformLayout();
    }
}
