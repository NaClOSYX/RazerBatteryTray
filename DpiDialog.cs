using System;
using System.Drawing;
using System.Windows.Forms;

sealed class DpiDialog : Form
{
    readonly NumericUpDown input;

    public DpiDialog(int current)
    {
        float dpi;
        using (Graphics g = CreateGraphics()) dpi = g.DpiX / 96f;
        if (dpi <= 0f) dpi = 1f;
        Func<int, int> S = delegate(int v) { return (int)Math.Round(v * dpi); };

        Text = "自定义 DPI";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font("Microsoft YaHei UI", 13f * dpi, FontStyle.Regular, GraphicsUnit.Pixel);
        ClientSize = new Size(S(280), S(122));
        BackColor = Color.FromArgb(249, 249, 249);

        Label label = new Label();
        label.Text = "输入 DPI（100 - 35000）：";
        label.AutoSize = true;
        label.Location = new Point(S(16), S(14));
        Controls.Add(label);

        int init = current;
        if (init < 100) init = 100;
        if (init > 35000) init = 35000;
        input = new NumericUpDown();
        input.Minimum = 100;
        input.Maximum = 35000;
        input.Increment = 50;
        input.Value = init;
        input.Location = new Point(S(16), S(40));
        input.Width = S(248);
        Controls.Add(input);

        Button ok = new Button();
        ok.Text = "确定";
        ok.DialogResult = DialogResult.OK;
        ok.Location = new Point(S(84), S(82));
        ok.Size = new Size(S(84), S(28));
        Controls.Add(ok);

        Button cancel = new Button();
        cancel.Text = "取消";
        cancel.DialogResult = DialogResult.Cancel;
        cancel.Location = new Point(S(180), S(82));
        cancel.Size = new Size(S(84), S(28));
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;

        Shown += delegate { input.Focus(); input.Select(0, input.Text.Length); };
    }

    public int Dpi { get { return (int)input.Value; } }
}
