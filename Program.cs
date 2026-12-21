using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;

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
        echo "net=$(cat /etc/wlan1/.last 2>/dev/null)"
        for f in /etc/wlan1/*.conf; do [ -f "$f" ] && echo "p:$(basename "$f" .conf)=$(sed -n 's/^[[:space:]]*ssid=//p' "$f" | head -n1)"; done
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
        menu.Opening += (_, e) => { Build(menu); e.Cancel = false; };
        Build(menu);
        icon.ContextMenuStrip = menu;
        var show = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) show.Invoke(icon, null); };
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
        state = color;
        icon.Icon = Colored(color);
        icon.Text = text.Length > 127 ? text[..127] : text;
    }

    readonly Dictionary<string, string> saved = new();   // профиль -> SSID в hex
    Process overlay;
    Color state = Color.Gray;

    void Build(ContextMenuStrip m)
    {
        m.Items.Clear();
        foreach (var line in details.Split('\n')) m.Items.Add(line).Enabled = false;
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Проверить статус", null, async (_, _) => await Refresh(true));
        m.Items.Add("Включить", null, async (_, _) => await Command("on"));
        m.Items.Add("Выключить", null, async (_, _) => await Command("off"));
        var limit = DateTime.Now.AddDays(-cfg.RecentDays);
        Sub("Недавние сети", cfg.Recent.Where(r => r.Value > limit && saved.ContainsKey(r.Key)).OrderByDescending(r => r.Value).Select(r => r.Key));
        Sub("Сохранённые сети", saved.Keys.OrderBy(k => k));
        m.Items.Add("Сканировать эфир…", null, (_, _) => new ScanForm(Scan, Connect).Show());
        m.Items.Add("Настройки…", null, async (_, _) => await Edit());
        m.Items.Add("Выход", null, (_, _) => { icon.Visible = false; router.Dispose(); ExitThread(); });

        void Sub(string title, IEnumerable<string> names)
        {
            var item = new ToolStripMenuItem(title);
            foreach (var n in names) item.DropDownItems.Add(n.Replace("&", "&&"), null, async (_, _) => await Command("on " + n));
            item.Enabled = item.DropDownItems.Count > 0;
            m.Items.Add(item);
        }
    }

    void Notify(string title, string text)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "Overlay.exe");
        if (!cfg.Overlay || !File.Exists(exe)) { icon.ShowBalloonTip(6000, title, text, ToolTipIcon.None); return; }
        try { overlay?.Kill(); } catch { }
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        string Safe(string t) => t.Replace("<", "‹").Replace(">", "›").Replace("\n", "<br>");
        foreach (var a in new[] { "--title", Safe(title), "--text", Safe(text), "--corner", "bottom-right",
            "--timeout", cfg.OverlayTimeout.ToString(), "--opacity", cfg.OverlayOpacity.ToString(),
            "--width", cfg.OverlayWidth.ToString(), "--height", cfg.OverlayHeight.ToString(), "--bg-color", cfg.OverlayBg,
            "--title-color", $"#{state.R:x2}{state.G:x2}{state.B:x2}" }.Concat(cfg.OverlayArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            psi.ArgumentList.Add(a);
        try { overlay = Process.Start(psi); }
        catch (Exception e) { icon.ShowBalloonTip(6000, "Overlay не запустился", e.Message, ToolTipIcon.Error); }
    }

    async Task Refresh(bool show = false)
    {
        await gate.WaitAsync();
        var before = (state, Head(details));
        try
        {
            var v = (await router.Run(StatusScript)).Split('\n')
                .Select(l => l.Split('=', 2)).Where(a => a.Length == 2)
                .ToDictionary(a => a[0], a => a[1].Trim());
            string Get(string k) => v.GetValueOrDefault(k, "");
            saved.Clear();
            foreach (var p in v.Where(p => p.Key.StartsWith("p:"))) saved[p.Key[2..]] = p.Value;
            if (Get("on") == "1" && Get("ssid") != "" && Get("net") != "") { cfg.Recent[Get("net")] = DateTime.Now; cfg.Save(); }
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
        // оверлей: по кнопке, при смене состояния или сети, либо при каждом опросе
        if (show || cfg.OverlayAlways || before != (state, Head(details))) Notify("wlan1", details);
    }

    // первая строка без уровня сигнала, чтобы его колебания не считались сменой состояния
    static string Head(string text) => Regex.Replace(text.Split('\n')[0], @" -?\d+ dBm.*", "");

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

    async Task Command(string name)
    {
        await gate.WaitAsync();
        string output = "";
        try
        {
            Notify("wlan1", $"Выполняется wlan1 {name}…");
            output = await router.Run($"wlan1 {name} </dev/null >/tmp/wlan1-gui.out 2>&1; tail -n 4 /tmp/wlan1-gui.out", 180);
        }
        catch (Exception e) { output = e.Message; }
        finally { gate.Release(); }
        await Refresh(true);
        if (name != "off" && state != Color.LimeGreen) MessageBox.Show(details + "\n\n" + output, "wlan1 " + name);
    }

    // строки: номер|сигнал|SSID|канал|ширина|защита|hex
    async Task<List<string[]>> Scan()
    {
        await gate.WaitAsync();
        try
        {
            var text = await router.Run("rm -f /tmp/wlan1-scan.list; wlan1 scan </dev/null >/dev/null 2>&1; cat /tmp/wlan1-scan.list", 90);
            return text.Split('\n').Select(l => l.Split('|')).Where(a => a.Length == 7).ToList();
        }
        finally { gate.Release(); }
    }

    async Task Connect(string[] net)
    {
        string hex = net[6].Trim(), sec = net[5];
        if (!Regex.IsMatch(hex, "^[0-9a-f]+$")) return;
        if (sec is "WPA3" or "EAP" or "WEP") { MessageBox.Show($"Защита {sec} не поддерживается скриптом"); return; }
        var name = saved.FirstOrDefault(p => p.Value == hex).Key;
        if (name != null && (sec == "open" || MessageBox.Show("Подключиться с сохранённым паролем?\n«Нет» — ввести новый.", name, MessageBoxButtons.YesNo) == DialogResult.Yes))
        { await Command("on " + name); return; }
        var pass = "";
        if (sec != "open")
        {
            pass = ScanForm.AskPassword(net[2]);
            if (pass == null) return;
            if (pass.Length < 8 || pass.Length > 64 || pass.Contains('\n')) { MessageBox.Show("Пароль WPA: 8–63 символа или 64 hex"); return; }
        }
        if (name == null)
        {
            name = Regex.Replace(net[2], "[^A-Za-z0-9._-]", "_");
            if (!name.Any(char.IsLetterOrDigit) || saved.ContainsKey(name)) name = "net-" + hex[..Math.Min(12, hex.Length)];
        }
        var psk = pass == "" ? "    key_mgmt=NONE" : $"    psk={(pass.Length == 64 ? pass : $"\"{pass}\"")}\n    key_mgmt=WPA-PSK";
        await gate.WaitAsync();
        try { await router.Run($"mkdir -p /etc/wlan1; umask 077; cat > /etc/wlan1/{name}.conf <<'WLAN1_END'\nnetwork={{\n    ssid={hex}\n{psk}\n}}\nWLAN1_END\n"); }
        catch (Exception e) { MessageBox.Show(e.Message); return; }
        finally { gate.Release(); }
        await Command("on " + name);
    }

    Form open;
    async Task Edit()
    {
        if (open != null) { open.Activate(); return; }
        using var f = open = new Form { Text = "wlan1 — настройки", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false };
        var root = new FlowLayoutPanel { AutoSize = true, Padding = new Padding(8), WrapContents = false };
        FlowLayoutPanel Column() { var p = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false }; root.Controls.Add(p); return p; }
        var left = Column(); var right = Column();
        T Add<T>(FlowLayoutPanel to, string label, T c) where T : Control
        {
            to.Controls.Add(new Label { Text = label, AutoSize = true });
            c.Width = to == left ? 380 : 240; to.Controls.Add(c); return c;
        }
        NumericUpDown Num(FlowLayoutPanel to, string label, int value, int min, int max) =>
            Add(to, label, new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max) });
        var user = Add(left, "Логин", new TextBox { Text = cfg.User });
        var pass = Add(left, "Пароль", new TextBox { Text = cfg.Password, UseSystemPasswordChar = true });
        var addr = Add(left, "Адреса: хост:порт [socks5://логин:пароль@хост:порт]",
            new TextBox { Multiline = true, Height = 100, ScrollBars = ScrollBars.Vertical, Text = cfg.Addresses.Replace("\r", "").Replace("\n", Environment.NewLine) });
        var poll = Num(left, "Мониторинг раз в, секунд", cfg.PollSeconds, 5, 3600);
        var days = Num(left, "Помнить недавние сети, дней", cfg.RecentDays, 1, 365);
        var on = Add(right, "Оверлей", new CheckBox { Text = "Использовать Overlay.exe", Checked = cfg.Overlay });
        var always = Add(right, "", new CheckBox { Text = "Показывать при каждом опросе", Checked = cfg.OverlayAlways });
        var time = Num(right, "Скрывать через, секунд (0 — никогда)", cfg.OverlayTimeout, 0, 3600);
        var alpha = Num(right, "Непрозрачность, %", cfg.OverlayOpacity, 10, 100);
        var w = Num(right, "Ширина", cfg.OverlayWidth, 150, 1200);
        var h = Num(right, "Высота", cfg.OverlayHeight, 80, 800);
        var bg = Add(right, "Цвет фона (#RRGGBB)", new TextBox { Text = cfg.OverlayBg });
        var args = Add(right, "Доп. параметры Overlay (без пробелов в значениях)", new TextBox { Text = cfg.OverlayArgs });
        var save = new Button { Text = "Сохранить", AutoSize = true, DialogResult = DialogResult.OK };
        left.Controls.Add(save); f.Controls.Add(root); f.AcceptButton = save;
        var result = f.ShowDialog();
        open = null;
        if (result != DialogResult.OK) return;
        await gate.WaitAsync();
        cfg.User = user.Text; cfg.Password = pass.Text; cfg.Addresses = addr.Text; cfg.PollSeconds = (int)poll.Value; cfg.RecentDays = (int)days.Value;
        cfg.Overlay = on.Checked; cfg.OverlayAlways = always.Checked; cfg.OverlayTimeout = (int)time.Value; cfg.OverlayOpacity = (int)alpha.Value;
        cfg.OverlayWidth = (int)w.Value; cfg.OverlayHeight = (int)h.Value; cfg.OverlayBg = bg.Text; cfg.OverlayArgs = args.Text;
        cfg.Save();
        router.Dispose(); router = new Router(cfg);
        timer.Interval = cfg.PollSeconds * 1000;
        gate.Release();
        await Refresh(true);
    }
}
