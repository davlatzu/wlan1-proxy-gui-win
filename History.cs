class TableForm : Form
{
    public TableForm(string title, string[] cols, List<string[]> rows)
    {
        Text = title; Width = 940; Height = 540; StartPosition = FormStartPosition.CenterScreen;
        var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells, SelectionMode = DataGridViewSelectionMode.FullRowSelect };
        foreach (var c in cols) grid.Columns.Add(c, c);
        foreach (var r in rows) grid.Rows.Add(r.Cast<object>().ToArray());
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var ok = new Button { Text = "OK", Width = 90, DialogResult = DialogResult.OK };
        var copy = new Button { Text = "Копировать", Width = 110 };
        copy.Click += (_, _) => Clipboard.SetText(string.Join("\r\n", new[] { string.Join("\t", cols) }.Concat(rows.Select(r => string.Join("\t", r)))));
        bar.Controls.Add(ok); bar.Controls.Add(copy);
        Controls.Add(grid); Controls.Add(bar);
        AcceptButton = ok; CancelButton = ok;
        Shown += (_, _) => { TopMost = true; TopMost = false; Activate(); };
    }
}

// Журнал обнаружения сетей: discovery.log рядом с программой, строка на обнаружение (не чаще раза в 30 минут на сеть)
static class DiscoveryLog
{
    public record Entry(DateTime Time, string Hex, int Signal, string Channel, string Width, string Sec);
    static string FilePath => Path.Combine(AppContext.BaseDirectory, "discovery.log");
    static List<Entry> all;
    static readonly object Lock = new();

    static void Load(int days)
    {
        if (all != null) return;
        all = new List<Entry>(); bool pruned = false;
        var limit = DateTime.Now.AddDays(-days);
        try
        {
            foreach (var line in File.ReadLines(FilePath))
            {
                var f = line.Split('|');
                if (f.Length != 6 || !DateTime.TryParse(f[0], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t)) continue;
                if (t < limit) { pruned = true; continue; }
                all.Add(new Entry(t, f[1], int.TryParse(f[2], out var s) ? s : 0, f[3], f[4], f[5]));
            }
        }
        catch { }
        if (pruned) Rewrite();
    }
    static string Line(Entry e) => $"{e.Time:yyyy-MM-ddTHH:mm:ss}|{e.Hex}|{e.Signal}|{e.Channel}|{e.Width}|{e.Sec}";
    static void Rewrite()
    {
        try { var tmp = FilePath + ".tmp"; File.WriteAllLines(tmp, all.Select(Line)); File.Move(tmp, FilePath, true); } catch { }
    }

    public static void Record(List<string[]> nets, int days)
    {
        lock (Lock)
        {
            Load(days);
            var last = all.GroupBy(e => e.Hex).ToDictionary(g => g.Key, g => g.Last());
            var add = new List<Entry>();
            foreach (var n in nets)
            {
                var hex = n[6].Trim().ToLowerInvariant(); if (hex == "") continue;
                if (last.TryGetValue(hex, out var l) && DateTime.Now - l.Time < TimeSpan.FromMinutes(30) && l.Channel == n[3] && l.Sec == n[5]) continue;
                add.Add(new Entry(DateTime.Now, hex, int.TryParse(n[1], out var s) ? s : 0, n[3], n[4], n[5]));
            }
            if (add.Count == 0) return;
            all.AddRange(add);
            try { File.AppendAllLines(FilePath, add.Select(Line)); } catch { }
        }
    }

    public static List<Entry> For(string hex, int days)
    {
        lock (Lock) { Load(days); return all.Where(e => e.Hex == hex.ToLowerInvariant()).OrderBy(e => e.Time).ToList(); }
    }
}
