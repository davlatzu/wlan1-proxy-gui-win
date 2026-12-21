using System.Drawing.Drawing2D;

class Radar : Control
{
    readonly System.Windows.Forms.Timer timer = new() { Interval = 33 };
    float angle;
    public Radar()
    {
        DoubleBuffered = true; Height = 140; Dock = DockStyle.Top; BackColor = Color.FromArgb(14, 22, 30);
        timer.Tick += (_, _) => { angle = (angle + 5) % 360; Invalidate(); };
        VisibleChanged += (_, _) => timer.Enabled = Visible;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = Width / 2f, cy = Height / 2f, r = Height / 2f - 8;
        using var ring = new Pen(Color.FromArgb(60, 120, 220, 140));
        for (int i = 1; i <= 3; i++) g.DrawEllipse(ring, cx - r * i / 3, cy - r * i / 3, r * i * 2 / 3, r * i * 2 / 3);
        for (int i = 0; i < 24; i++)   // затухающий след луча
        {
            using var beam = new SolidBrush(Color.FromArgb(110 - i * 4, 50, 230, 110));
            g.FillPie(beam, cx - r, cy - r, r * 2, r * 2, angle - i * 3, 3.5f);
        }
        foreach (var (a, d) in new[] { (40, .8f), (135, .5f), (220, .9f), (310, .65f) })   // «точки доступа»
        {
            int age = (int)(angle - a + 360) % 360;
            using var dot = new SolidBrush(Color.FromArgb(Math.Max(20, 255 - age), 170, 255, 190));
            g.FillEllipse(dot, cx + (float)Math.Cos(a * Math.PI / 180) * r * d - 4, cy + (float)Math.Sin(a * Math.PI / 180) * r * d - 4, 8, 8);
        }
    }
    protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }
}

class ScanForm : Form
{
    public ScanForm(Func<Task<List<string[]>>> scan, Func<string[], Task> connect, List<string[]> cache, string current, Func<string, bool> known)
    {
        Text = "wlan1 — эфир"; Width = 600; Height = 520; StartPosition = FormStartPosition.CenterScreen;
        var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false };
        foreach (var (t, w) in new[] { ("", 40), ("Сеть", 260), ("dBm", 70), ("Канал", 70), ("Защита", 90) }) list.Columns.Add(t, w);
        var radar = new Radar();
        var again = new Button { Text = "Сканировать заново", Dock = DockStyle.Bottom, Height = 32 };
        var go = new Button { Text = "Подключиться", Dock = DockStyle.Bottom, Height = 32 };
        Controls.Add(list); Controls.Add(radar); Controls.Add(go); Controls.Add(again);

        void Show(List<string[]> nets)
        {
            list.BeginUpdate(); list.Items.Clear();
            foreach (var n in nets.OrderByDescending(n => int.TryParse(n[1], out var s) ? s : -200))
            {
                bool active = n[6].Trim() == current;
                var item = new ListViewItem(new[] { active ? "✓" : known(n[6].Trim()) ? "🕕" : "", n[2], n[1], n[3], n[5] }) { Tag = n };
                if (active) { item.BackColor = Color.FromArgb(200, 240, 200); item.Font = new Font(list.Font, FontStyle.Bold); }
                list.Items.Add(item);
            }
            list.EndUpdate();
        }
        async Task Fill()
        {
            again.Enabled = false; radar.Visible = true; Text = "wlan1 — сканирование… (пока показаны прошлые результаты)";
            try
            {
                var nets = await scan();
                if (IsDisposed) return;
                Show(nets); Text = $"wlan1 — найдено сетей: {nets.Count}";
            }
            catch (Exception e) { if (IsDisposed) return; Text = "wlan1 — ошибка: " + e.Message; }
            again.Enabled = true; radar.Visible = false;
        }
        async Task Go()
        {
            if (list.SelectedItems.Count == 0) return;
            var net = (string[])list.SelectedItems[0].Tag;
            Close();
            await connect(net);
        }
        again.Click += async (_, _) => await Fill();
        go.Click += async (_, _) => await Go();
        list.DoubleClick += async (_, _) => await Go();
        Shown += async (_, _) => { Show(cache); await Fill(); };
    }

    public static string AskPassword(string ssid)
    {
        using var f = new Form { Text = "Пароль: " + ssid, Width = 380, Height = 130, StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog };
        var box = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true };
        var ok = new Button { Text = "Подключиться", Dock = DockStyle.Bottom, Height = 32, DialogResult = DialogResult.OK };
        f.Controls.Add(box); f.Controls.Add(ok); f.AcceptButton = ok;
        return f.ShowDialog() == DialogResult.OK ? box.Text : null;
    }
}
