using System.Drawing.Drawing2D;

class Radar : Control
{
    readonly System.Windows.Forms.Timer timer = new() { Interval = 33 };
    float angle;
    public Radar()
    {
        DoubleBuffered = true; Height = 120; Dock = DockStyle.Top; BackColor = Color.FromArgb(14, 22, 30);
        timer.Tick += (_, _) => { angle = (angle + 5) % 360; Invalidate(); };
        VisibleChanged += (_, _) => timer.Enabled = Visible;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = Width / 2f, cy = Height / 2f, r = Height / 2f - 8;
        using var ring = new Pen(Color.FromArgb(60, 120, 220, 140));
        for (int i = 1; i <= 3; i++) g.DrawEllipse(ring, cx - r * i / 3, cy - r * i / 3, r * i * 2 / 3, r * i * 2 / 3);
        for (int i = 0; i < 24; i++)
        {
            using var beam = new SolidBrush(Color.FromArgb(110 - i * 4, 50, 230, 110));
            g.FillPie(beam, cx - r, cy - r, r * 2, r * 2, angle - i * 3, 3.5f);
        }
        foreach (var (a, d) in new[] { (40, .8f), (135, .5f), (220, .9f), (310, .65f) })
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
    public static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalMinutes < 1 ? "только что" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} мин назад" : d.TotalDays < 1 ? $"{(int)d.TotalHours} ч назад" : $"{(int)d.TotalDays} дн назад ({t:dd.MM.yyyy})";
    }

    public ScanForm(IHost host, Func<Task<List<string[]>>> scan, Func<string[], Task> connect, List<string[]> cache, Func<string> current, Func<string, bool> known, int scanSecs)
    {
        Text = "wlan1 — эфир"; Width = 980; Height = 640; StartPosition = FormStartPosition.CenterScreen;
        var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, ShowGroups = true };
        foreach (var (t, w) in new[] { ("", 36), ("Сеть", 200), ("dBm", 50), ("Канал", 55), ("Защита", 60), ("Доверие", 85), ("Личность в сети (последняя)", 230), ("Последний раз видна", 170) }) list.Columns.Add(t, w);
        var gNow = new ListViewGroup("Видны сейчас"); var gSeen = new ListViewGroup("Ранее обнаруженные, сейчас не видны (сигнал — из последнего раза)");
        list.Groups.AddRange(new[] { gNow, gSeen });
        var radar = new Radar();
        var status = new StatusBar { Dock = DockStyle.Fill };
        var again = new Button { Text = "Сканировать заново", Dock = DockStyle.Fill };
        var go = new Button { Text = "Подключиться", Dock = DockStyle.Fill };
        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 96, ColumnCount = 1, RowCount = 3 };
        bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 30)); bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 33)); bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
        bottom.Controls.Add(status, 0, 0); bottom.Controls.Add(go, 0, 1); bottom.Controls.Add(again, 0, 2);
        Controls.Add(list); Controls.Add(radar); Controls.Add(bottom);

        var shown = new List<string[]>();
        void Render(List<string[]> nets)
        {
            shown = nets; var cur = current();
            list.BeginUpdate(); list.Items.Clear();
            string[] Cols(string[] n, string mark, string seen)
            {
                var info = host.InfoFor(n[6].Trim());
                return new[] { mark, n[2], n[1], n[3], n[5], info == null ? "" : info.Trusted == true ? "доверенная" : "нет", info?.Identity ?? "", seen };
            }
            var visible = new HashSet<string>();
            foreach (var n in nets.OrderByDescending(n => int.TryParse(n[1], out var s) ? s : -200))
            {
                var hex = n[6].Trim().ToLowerInvariant(); visible.Add(hex);
                bool active = hex == cur;
                var item = new ListViewItem(Cols(n, active ? "✓" : known(hex) ? "🕕" : "", "сейчас")) { Tag = n, Group = gNow };
                if (active) { item.BackColor = Color.FromArgb(200, 240, 200); item.Font = new Font(list.Font, FontStyle.Bold); }
                list.Items.Add(item);
            }
            foreach (var (n, seen) in host.SeenNets(visible))
                list.Items.Add(new ListViewItem(Cols(n, known(n[6]) ? "🕕" : "", Ago(seen))) { Tag = n, Group = gSeen, ForeColor = Color.DimGray });
            list.EndUpdate();
        }
        async Task Fill()
        {
            again.Enabled = false; radar.Visible = true;
            status.Set(new Op(true, $"Сканирование эфира (по настройкам {scanSecs} с)…", false, ""));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var nets = await scan();
                if (IsDisposed) return;
                Render(nets); status.Set(new Op(false, $"Найдено сетей: {nets.Count} · {host.LastScanInfo}, всего {(int)sw.Elapsed.TotalSeconds} с", false, ""));
            }
            catch (Exception e) { if (IsDisposed) return; status.Set(new Op(false, "Ошибка сканирования: " + e.Message, true, e.ToString())); }
            again.Enabled = true; radar.Visible = false;
        }
        async Task Go()
        {
            if (list.SelectedItems.Count == 0) return;
            await connect((string[])list.SelectedItems[0].Tag);
        }
        Action<Op> onOp = o => { if (IsDisposed) return; status.Set(o); if (!o.Busy) Render(shown); };
        host.OpChanged += onOp;
        Disposed += (_, _) => host.OpChanged -= onOp;
        var menu = new ContextMenuStrip(); list.ContextMenuStrip = menu;
        list.MouseDown += (_, e) => { if (e.Button == MouseButtons.Right && list.GetItemAt(e.X, e.Y) is { } it) { list.SelectedItems.Clear(); it.Selected = true; } };
        menu.Opening += (_, e) =>
        {
            menu.Items.Clear();
            if (list.SelectedItems.Count == 0) { e.Cancel = true; return; }
            var net = (string[])list.SelectedItems[0].Tag;
            menu.Items.Add("Подключиться", null, async (_, _) => await connect(net));
            var info = host.InfoFor(net[6].Trim());
            if (info == null) menu.Items.Add("Доверие: сначала сохраните сеть (подключитесь к ней)").Enabled = false;
            else menu.Items.Add(info.Trusted == true ? "Убрать из доверенных (маскировка)" : "Сделать доверенной (настоящие MAC и имя)", null, async (_, _) => await host.SetTrust(info.Profile, info.Trusted != true));
            menu.Items.Add("История обнаружения…", null, async (_, _) => await host.ShowDiscovery(net[2], net[6].Trim().ToLowerInvariant()));
            menu.Items.Add("История подключений…", null, async (_, _) => await host.ShowConnections(net[2], null));
        };
        again.Click += async (_, _) => await Fill();
        go.Click += async (_, _) => await Go();
        list.DoubleClick += async (_, _) => await Go();
        WinPos.Track(this, host, "scan");
        Shown += async (_, _) => { Render(cache); await Fill(); };
    }

    public static string AskPassword(string ssid, bool unknownSecurity = false)
    {
        using var f = new Form { Text = "Пароль: " + ssid, Width = 400, Height = unknownSecurity ? 160 : 130, StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog };
        var box = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true };
        var ok = new Button { Text = "Подключиться", Dock = DockStyle.Bottom, Height = 32, DialogResult = DialogResult.OK };
        f.Controls.Add(box);
        if (unknownSecurity) f.Controls.Add(new Label { Text = "Тип защиты неизвестен (сеть давно не видна): пустой пароль — открытая сеть.", Dock = DockStyle.Top, Height = 30 });
        f.Controls.Add(ok); f.AcceptButton = ok;
        return f.ShowDialog() == DialogResult.OK ? box.Text : null;
    }
}
