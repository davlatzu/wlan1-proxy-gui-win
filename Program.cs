static class Program
{
    [STAThread]
    static void Main()
    {
        using var one = new Mutex(true, "wlan1-proxy-gui", out bool first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        Application.Run(new Tray());
    }
}

class Tray : ApplicationContext
{
    // Лёгкий опрос: на роутер ничего устанавливать не нужно
    const string StatusScript = """
        command -v wlan1 >/dev/null || { echo missing=1; exit; }
        l=$(iw dev wlan1 link 2>/dev/null)
        printf 'ssid=%b\n' "$(echo "$l" | sed -n 's/^[[:space:]]*SSID: //p')"
        echo "signal=$(echo "$l" | sed -n 's/^[[:space:]]*signal: //p')"
        echo "ip=$(ip -4 -o addr show dev wlan1 2>/dev/null | awk '{print $4}' | head -n1)"
        kill -0 "$(cat /var/run/wlan1-wpa.pid 2>/dev/null)" 2>/dev/null && echo on=1
        kill -0 "$(cat /var/run/wlan1-3proxy.pid 2>/dev/null)" 2>/dev/null && echo proxy=1
        curl -4 -s -o /dev/null -m 5 --interface wlan1 http://1.1.1.1 2>/dev/null && echo inet=1
        """;

    Settings cfg = Settings.Load();
    Router router;
    readonly NotifyIcon icon = new() { Visible = true };
    readonly System.Windows.Forms.Timer timer = new();
    readonly SemaphoreSlim gate = new(1, 1);
    readonly Dictionary<Color, Icon> icons = new();
    string details = "Подключение…";

    public Tray()
    {
        router = new Router(cfg);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Статус", null, (_, _) => ShowDetails());
        menu.Items.Add("Включить", null, async (_, _) => await Command("on"));
        menu.Items.Add("Выключить", null, async (_, _) => await Command("off"));
        menu.Items.Add("Настройки…", null, async (_, _) => await Edit());
        menu.Items.Add("Выход", null, (_, _) => { icon.Visible = false; router.Dispose(); ExitThread(); });
        icon.ContextMenuStrip = menu;
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowDetails(); };
        Set(Color.Gray, "Подключение…");
        timer.Interval = Math.Max(5, cfg.PollSeconds) * 1000;
        timer.Tick += async (_, _) => { if (gate.CurrentCount > 0) await Refresh(); };
        timer.Start();
        var start = new System.Windows.Forms.Timer { Interval = 100 };
        start.Tick += async (_, _) => { start.Dispose(); if (cfg.Password == "") await Edit(); else await Refresh(); };
        start.Start();
    }

    Icon Colored(Color color)
    {
        if (icons.TryGetValue(color, out var ready)) return ready;
        using var bmp = new Bitmap(typeof(Tray).Assembly.GetManifestResourceStream("icon.png"));
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
            {
                var p = bmp.GetPixel(x, y);   // перекрашиваем только жёлтый фон
                if (p.R > 200 && p.G > 200 && p.R - p.B > 30) bmp.SetPixel(x, y, Color.FromArgb(p.A, color));
            }
        using var small = new Bitmap(bmp, 32, 32);
        return icons[color] = Icon.FromHandle(small.GetHicon());
    }

    void Set(Color color, string text)
    {
        details = text;
        icon.Icon = Colored(color);
        icon.Text = text.Length > 127 ? text[..127] : text;
    }

    void ShowDetails() => icon.ShowBalloonTip(5000, "wlan1", details, ToolTipIcon.None);

    async Task Refresh()
    {
        await gate.WaitAsync();
        try
        {
            var v = (await router.Run(StatusScript)).Split('\n')
                .Select(l => l.Split('=', 2)).Where(a => a.Length == 2)
                .ToDictionary(a => a[0], a => a[1].Trim());
            string Get(string k) => v.GetValueOrDefault(k, "");
            if (Get("missing") == "1") Set(Color.Red, "На роутере не найден wlan1");
            else if (Get("on") != "1") Set(Color.Gray, $"wlan1 выключен\nРоутер: {router.Address}");
            else
            {
                bool ok = Get("inet") == "1" && Get("proxy") == "1";
                Set(ok ? Color.LimeGreen : Color.Gold,
                    $"{(Get("ssid") == "" ? "не подключено к сети" : Get("ssid"))} {Get("signal")}\nИнтернет: {(Get("inet") == "1" ? "есть" : "нет")}, прокси: {(Get("proxy") == "1" ? "работает" : "нет")}\nIP: {Get("ip")}\nРоутер: {router.Address}");
            }
            if (router.KeyChanged)
            {
                router.KeyChanged = false;
                icon.ShowBalloonTip(5000, "wlan1", "Ключ SSH роутера изменился (принят автоматически)", ToolTipIcon.Warning);
            }
        }
        catch (Exception e) { Set(Color.Red, "Роутер недоступен: " + e.Message); }
        finally { gate.Release(); }
    }

    async Task Command(string name)
    {
        await gate.WaitAsync();
        try
        {
            icon.ShowBalloonTip(3000, "wlan1", $"Выполняется wlan1 {name}…", ToolTipIcon.Info);
            var output = await router.Run($"wlan1 {name} </dev/null >/tmp/wlan1-gui.out 2>&1; tail -n 6 /tmp/wlan1-gui.out", 180);
            icon.ShowBalloonTip(8000, "wlan1 " + name, output.Trim() == "" ? "Готово" : output.Trim(), ToolTipIcon.None);
        }
        catch (Exception e) { icon.ShowBalloonTip(8000, "Ошибка", e.Message, ToolTipIcon.Error); }
        finally { gate.Release(); }
        await Refresh();
    }

    Form open;
    async Task Edit()
    {
        if (open != null) { open.Activate(); return; }
        using var f = open = new Form { Text = "wlan1 — настройки", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false };
        var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(12) };
        T Add<T>(string label, T c) where T : Control
        {
            panel.Controls.Add(new Label { Text = label, AutoSize = true });
            c.Width = 420; panel.Controls.Add(c); return c;
        }
        var user = Add("Логин", new TextBox { Text = cfg.User });
        var pass = Add("Пароль", new TextBox { Text = cfg.Password, UseSystemPasswordChar = true });
        var addr = Add("Адреса по приоритету: хост:порт [socks5://логин:пароль@хост:порт]",
            new TextBox { Multiline = true, Height = 100, ScrollBars = ScrollBars.Vertical, Text = cfg.Addresses.Replace("\r", "").Replace("\n", Environment.NewLine) });
        var poll = Add("Опрос, секунд", new NumericUpDown { Minimum = 5, Maximum = 600, Value = Math.Clamp(cfg.PollSeconds, 5, 600) });
        var save = new Button { Text = "Сохранить", AutoSize = true, DialogResult = DialogResult.OK };
        panel.Controls.Add(save); f.Controls.Add(panel); f.AcceptButton = save;
        var result = f.ShowDialog();
        open = null;
        if (result != DialogResult.OK) return;
        await gate.WaitAsync();
        cfg.User = user.Text; cfg.Password = pass.Text; cfg.Addresses = addr.Text; cfg.PollSeconds = (int)poll.Value;
        cfg.Save();
        router.Dispose(); router = new Router(cfg);
        timer.Interval = cfg.PollSeconds * 1000;
        gate.Release();
        await Refresh();
    }
}
