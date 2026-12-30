class ResultForm : Form
{
    readonly TextBox box = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 10) };
    public ResultForm(string title)
    {
        Text = title; Width = 680; Height = 480; StartPosition = FormStartPosition.CenterScreen;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var ok = new Button { Text = "OK", Width = 90, DialogResult = DialogResult.OK };
        var copy = new Button { Text = "Копировать", Width = 110 };
        copy.Click += (_, _) => { if (box.Text != "") Clipboard.SetText(box.Text); };
        bar.Controls.Add(ok); bar.Controls.Add(copy);
        Controls.Add(box); Controls.Add(bar);
        AcceptButton = ok; CancelButton = ok;
        Shown += (_, _) => { TopMost = true; TopMost = false; Activate(); };
    }
    public void Append(string text) { if (!IsDisposed) box.AppendText(text.Replace("\r", "").Replace("\n", Environment.NewLine)); }
}

static class TimerForm
{
    // секунды или 0, если отменено
    public static int Ask()
    {
        using var f = new Form { Text = "Таймер wlan1", Width = 330, Height = 150, StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false };
        var n = new NumericUpDown { Left = 14, Top = 16, Width = 80, Minimum = 1, Maximum = 999, Value = 30 };
        var unit = new ComboBox { Left = 104, Top = 16, Width = 120, DropDownStyle = ComboBoxStyle.DropDownList };
        unit.Items.AddRange(new object[] { "секунд", "минут", "часов", "дней" }); unit.SelectedIndex = 1;
        var ok = new Button { Text = "Запустить", Left = 14, Top = 56, Width = 110, DialogResult = DialogResult.OK };
        f.Controls.AddRange(new Control[] { new Label { Text = "Через сколько выключить wlan1 (интерфейс опустится):", Left = 14, Top = -2, Width = 300 }, n, unit, ok });
        f.AcceptButton = ok;
        while (f.ShowDialog() == DialogResult.OK)
        {
            long sec = (long)n.Value * new[] { 1L, 60, 3600, 86400 }[unit.SelectedIndex];
            if (sec >= 10 && sec <= 365L * 86400) return (int)sec;
            MessageBox.Show("Допустимо от 10 секунд до 365 дней");
        }
        return 0;
    }
}

// Полоса состояния операции: вращающийся индикатор, отсчёт секунд, ошибка; клик по ошибке — подробности
class StatusBar : Control
{
    readonly System.Windows.Forms.Timer timer = new() { Interval = 50 };
    Op op = new(false, "", false, "");
    DateTime start, changed;
    float angle;

    public StatusBar()
    {
        DoubleBuffered = true; Height = 30;
        timer.Tick += (_, _) =>
        {
            angle = (angle + 14) % 360;
            if (!op.Busy && !op.Error && op.Text != "" && DateTime.Now - changed > TimeSpan.FromSeconds(20)) { op = new(false, "", false, ""); timer.Stop(); }
            Invalidate();
        };
        Click += (_, _) =>
        {
            if (op.Busy || op.Details == "") return;
            var f = new ResultForm("Подробности"); f.Show(); f.Append(op.Details);
        };
    }

    public void Set(Op o)
    {
        if (o.Busy && (!op.Busy || op.Text != o.Text)) start = DateTime.Now;
        op = o; changed = DateTime.Now;
        Cursor = o.Details != "" && !o.Busy ? Cursors.Hand : Cursors.Default;
        if (o.Busy || o.Text != "") timer.Start();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(op.Text == "" ? SystemColors.Control : op.Error ? Color.FromArgb(253, 231, 231) : op.Busy ? Color.FromArgb(232, 240, 254) : Color.FromArgb(230, 244, 234));
        if (op.Text == "") return;
        int x = 10;
        if (op.Busy)
        {
            using var pen = new Pen(Color.FromArgb(40, 110, 220), 3) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            g.DrawArc(pen, 10, (Height - 16) / 2, 16, 16, angle, 250);
            x = 36;
        }
        var text = op.Busy ? $"{op.Text} {(int)(DateTime.Now - start).TotalSeconds} с" : op.Text + (op.Details != "" && op.Error ? "   (щёлкните — подробности)" : "");
        TextRenderer.DrawText(g, text, Font, new Rectangle(x, 0, Width - x - 6, Height), op.Error ? Color.FromArgb(150, 20, 20) : Color.Black,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
    protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }
}

static class Dialogs
{
    public static string Prompt(string title, string label, string initial)
    {
        using var f = new Form { Text = title, Width = 460, Height = 170, StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false };
        var box = new TextBox { Left = 14, Top = 56, Width = 415, Text = initial };
        var ok = new Button { Text = "OK", Left = 14, Top = 92, Width = 90, DialogResult = DialogResult.OK };
        f.Controls.AddRange(new Control[] { new Label { Text = label, Left = 14, Top = 8, Width = 420, Height = 44 }, box, ok });
        f.AcceptButton = ok;
        return f.ShowDialog() == DialogResult.OK ? box.Text.Trim() : null;
    }
}

// Запоминает размер и положение окна в настройках (ключ: main, scan)
static class WinPos
{
    public static void Track(Form f, IHost host, string key)
    {
        var v = host.LoadWindow(key)?.Split(',');
        if (v is { Length: 5 } && int.TryParse(v[0], out var x) && int.TryParse(v[1], out var y) && int.TryParse(v[2], out var w) && int.TryParse(v[3], out var h) && w >= 300 && h >= 200)
        {
            var r = new Rectangle(x, y, w, h);
            if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r))) { f.StartPosition = FormStartPosition.Manual; f.Bounds = r; }
            if (v[4] == "1") f.WindowState = FormWindowState.Maximized;
        }
        f.FormClosing += (_, _) =>
        {
            var b = f.WindowState == FormWindowState.Normal ? f.Bounds : f.RestoreBounds;
            host.SaveWindow(key, $"{b.X},{b.Y},{b.Width},{b.Height},{(f.WindowState == FormWindowState.Maximized ? 1 : 0)}");
        };
    }
}
