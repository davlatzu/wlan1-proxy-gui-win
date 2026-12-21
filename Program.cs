using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // С параметрами работаем как консольная команда: значок в трее не создаётся
        if (args.Length > 0) return Cli.Run(args);
        using var one = new Mutex(true, "wlan1-proxy-gui", out bool first);
        if (!first) return 0;
        ApplicationConfiguration.Initialize();
        try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "wlan1.cmd"), $"@\"%~dp0{Path.GetFileName(Environment.ProcessPath)}\" %*\r\n"); } catch { }
        Application.Run(new Tray());
        return 0;
    }
}

class Tray : ApplicationContext
{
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
        // команда из CMD изменила состояние — обновиться сразу
        var ui = new Control(); _ = ui.Handle;
        ThreadPool.RegisterWaitForSingleObject(new EventWaitHandle(false, EventResetMode.AutoReset, Core.Signal),
            (_, _) => ui.BeginInvoke(async () => await Refresh(true)), null, -1, false);
        var start = new System.Windows.Forms.Timer { Interval = 100 };
        start.Tick += async (_, _) => { start.Dispose(); if (cfg.Password == "") await Edit(); else await Refresh(true); };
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

    static string Hex(string ssid) => ssid == "" ? "" : Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(ssid)).ToLowerInvariant();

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
        m.Items.Add("Сканировать эфир…", null, (_, _) => new ScanForm(Scan, Connect, cfg.ScanCache, Hex(values.GetValueOrDefault("ssid", "")),
            hex => cfg.History.Contains(hex) || cfg.Recent.Keys.Any(k => saved.GetValueOrDefault(k) == hex)).Show());
        var notes = new ToolStripMenuItem("Оверлейные уведомления") { Checked = !cfg.Muted };
        notes.Click += (_, _) => { cfg.Muted = notes.Checked; cfg.Save(); if (cfg.Muted) try { overlay?.Kill(); } catch { } };
        m.Items.Add(notes);
        var auto = new ToolStripMenuItem("Запускать при входе в Windows") { Checked = Desktop.Autostart };
        auto.Click += (_, _) => Desktop.Autostart = !auto.Checked;
        m.Items.Add(auto);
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

    Dictionary<string, string> values = new();   // подстановки для шаблонов

    void Notify(string title, string text, Dictionary<string, string> test = null)
    {
        if (cfg.Muted && test == null) return;
        try { overlay?.Kill(); } catch { }
        try
        {
            overlay = Core.Overlay(cfg, values, state, title, text, test);
            if (overlay == null) icon.ShowBalloonTip(6000, title, text, ToolTipIcon.None);
            else _ = Desktop.KeepAboveTaskbar(overlay.Id);
        }
        catch (Exception e) { icon.ShowBalloonTip(6000, "Overlay не запустился", e.Message, ToolTipIcon.Error); }
    }

    // Проверка оверлея с ещё не сохранёнными параметрами
    void TestOverlay(Dictionary<string, string> pars) =>
        Notify("wlan1 — тест", values.ContainsKey("ssid") ? details : "Тестовое окно\nСеть: Example -55 dBm\nВнешний IP: 203.0.113.1", pars);

    void External()
    {
        var key = state == Color.LimeGreen ? "ok" : state == Color.Gold ? "noinet" : state == Color.Gray ? "off" : "error";
        var line = cfg.Commands.GetValueOrDefault(key, "");
        if (line == "") return;
        try { Process.Start(new ProcessStartInfo("cmd.exe", $"/s /c \"{Core.Fill(values, line, Core.Clean)}\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppContext.BaseDirectory }); }
        catch (Exception e) { icon.ShowBalloonTip(6000, "Команда не запустилась", e.Message, ToolTipIcon.Error); }
    }

    async Task Refresh(bool show = false)
    {
        await gate.WaitAsync();
        var before = (state, Head(details));
        try
        {
            var s = await Core.Status(router);
            saved.Clear(); foreach (var x in s.Saved) saved[x.Key] = x.Value;
            values = s.Values;
            if (s.Net != "") { cfg.Recent[s.Net] = DateTime.Now; cfg.History.Add(Hex(values["ssid"])); cfg.Save(); }
            Set(s.State, s.Text);
            if (router.KeyChanged)
            {
                router.KeyChanged = false;
                icon.ShowBalloonTip(5000, "wlan1", "Ключ SSH роутера изменился (принят автоматически)", ToolTipIcon.Warning);
            }
        }
        catch (Exception e) { values = new(); Set(Color.Red, "Роутер недоступен: " + e.Message); }
        finally { gate.Release(); }
        // оверлей: по кнопке, при смене состояния или сети, либо при каждом опросе
        if (show || cfg.OverlayAlways || before != (state, Head(details)))
        {
            values["text"] = details; values["state"] = Head(details);
            Notify("wlan1", details);
            External();
        }
    }

    // первая строка без уровня сигнала, чтобы его колебания не считались сменой состояния
    static string Head(string text) => Regex.Replace(text.Split('\n')[0], @" -?\d+ dBm.*", "");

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
            var nets = await Core.Scan(router);
            if (nets.Count > 0) { cfg.ScanCache = nets; cfg.Save(); }
            return nets;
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
        await gate.WaitAsync();
        try { name = await Core.SaveProfile(router, saved, net[2], hex, pass); }
        catch (Exception e) { MessageBox.Show(e.Message); return; }
        finally { gate.Release(); }
        await Command("on " + name);
    }

    Form open;
    async Task Edit()
    {
        if (open != null) { open.Activate(); return; }
        await gate.WaitAsync();   // опрос не должен читать настройки во время правки
        using var f = open = new SettingsForm(cfg, TestOverlay);
        var result = f.ShowDialog();
        open = null;
        if (result == DialogResult.OK)
        {
            try { cfg.Save(); }
            catch (Exception e) { MessageBox.Show("Не удалось сохранить настройки в папке программы: " + e.Message); }
            router.Dispose(); router = new Router(cfg);
            timer.Interval = cfg.PollSeconds * 1000;
        }
        gate.Release();
        if (result == DialogResult.OK) await Refresh(true);
    }
}
