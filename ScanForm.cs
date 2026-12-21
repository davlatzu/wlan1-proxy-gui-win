class ScanForm : Form
{
    public ScanForm(Func<Task<List<string[]>>> scan, Func<string[], Task> connect)
    {
        Text = "wlan1 — эфир"; Width = 560; Height = 420; StartPosition = FormStartPosition.CenterScreen;
        var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false };
        foreach (var (t, w) in new[] { ("Сеть", 250), ("dBm", 70), ("Канал", 70), ("Защита", 90) }) list.Columns.Add(t, w);
        var again = new Button { Text = "Сканировать заново", Dock = DockStyle.Bottom, Height = 32 };
        var go = new Button { Text = "Подключиться", Dock = DockStyle.Bottom, Height = 32 };
        Controls.Add(list); Controls.Add(go); Controls.Add(again);

        async Task Fill()
        {
            again.Enabled = go.Enabled = false; Text = "wlan1 — сканирование…"; list.Items.Clear();
            try
            {
                foreach (var n in await scan())
                    list.Items.Add(new ListViewItem(new[] { n[2], n[1], n[3], n[5] }) { Tag = n });
                Text = $"wlan1 — найдено сетей: {list.Items.Count}";
            }
            catch (Exception e) { Text = "wlan1 — ошибка: " + e.Message; }
            again.Enabled = go.Enabled = true;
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
        Shown += async (_, _) => await Fill();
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
