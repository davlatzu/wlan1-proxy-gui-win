using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // С параметрами работаем как консольная команда: значок в трее не создаётся
        bool hidden = args.Length == 1 && args[0] == "--tray";
        if (args.Length > 0 && !hidden) return Cli.Run(args);
        using var one = new Mutex(true, "wlan1-proxy-gui", out bool first);
        if (!first) return 0;
        if (Desktop.Autostart) Desktop.Autostart = true;   // обновить запись автозапуска (путь и --tray)
        ApplicationConfiguration.Initialize();
        try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "wlan1.cmd"), $"@\"%~dp0{Path.GetFileName(Environment.ProcessPath)}\" %*\r\n"); } catch { }
        Application.Run(new Tray(hidden));
        return 0;
    }
}

class Tray : ApplicationContext, IHost
{
    Settings cfg = Settings.Load();
    Router router;
    readonly NotifyIcon icon = new() { Visible = true };
    readonly System.Windows.Forms.Timer timer = new();
    readonly SemaphoreSlim gate = new(1, 1);
    readonly Dictionary<Color, Icon> icons = new();
    string details = "Подключение…";

    public Tray(bool hidden)
    {
        router = new Router(cfg);
        var menu = new ContextMenuStrip();
        menu.Opening += (_, e) => { Build(menu); e.Cancel = false; if (gate.CurrentCount > 0) _ = Refresh(); };
        Build(menu);
        icon.ContextMenuStrip = menu;
        var show = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
        icon.DoubleClick += (_, _) => OpenMain();
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) show.Invoke(icon, null); };
        Set(Color.Gray, "Подключение…");
        timer.Interval = Math.Max(5, cfg.PollSeconds) * 1000;
        timer.Tick += async (_, _) => { if (gate.CurrentCount > 0) await Refresh(); };
        timer.Start();
        recheck.Tick += async (_, _) => { recheck.Stop(); if (gate.CurrentCount > 0) await Refresh(); };
        blinkTimer.Tick += (_, _) =>
        {
            if (!blinkPhaseA && cfg.BlinkCycles > 0 && ++blinkCount >= cfg.BlinkCycles) { blinkTimer.Stop(); icon.Icon = blinkA; return; }
            blinkPhaseA = !blinkPhaseA; icon.Icon = blinkPhaseA ? blinkA : blinkB; blinkTimer.Interval = blinkPhaseA ? blinkMsA : blinkMsB;
        };
        if (cfg.LoadNote != null) icon.ShowBalloonTip(10000, "wlan1 — настройки", cfg.LoadNote, ToolTipIcon.Warning);
        // команда из CMD изменила состояние — обновиться сразу
        var ui = new Control(); _ = ui.Handle;
        ThreadPool.RegisterWaitForSingleObject(new EventWaitHandle(false, EventResetMode.AutoReset, Core.Signal),
            (_, _) => ui.BeginInvoke(async () => await Refresh(true)), null, -1, false);
        var start = new System.Windows.Forms.Timer { Interval = 100 };
        start.Tick += async (_, _) => { start.Dispose(); if ((cfg.ShowWindow && !hidden) || cfg.Password == "") OpenMain(cfg.Password == "" ? 1 : 0); if (cfg.Password != "") await Refresh(true); };
        start.Start();
    }

    // Иконки состояний: icons\<имя>.png рядом с программой, иначе встроенные
    Icon Colored(Color color)
    {
        if (icons.TryGetValue(color, out var ready)) return ready;
        var name = IconNames.GetValueOrDefault(color, "off");
        var custom = Path.Combine(cfg.IconsDir != "" ? cfg.IconsDir : Path.Combine(AppContext.BaseDirectory, "icons"), name + ".png");
        using var stream = File.Exists(custom) ? File.OpenRead(custom) : typeof(Tray).Assembly.GetManifestResourceStream($"icons/{name}.png");
        using var bmp = new Bitmap(stream);
        using var small = new Bitmap(bmp, 32, 32);
        return icons[color] = Icon.FromHandle(small.GetHicon());
    }

    static string Hex(string ssid) => ssid == "" ? "" : Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(ssid)).ToLowerInvariant();

    void Set(Color color, string text)
    {
        details = text;
        state = color;
        if (!blinking) icon.Icon = Colored(color);
        icon.Text = text.Length > 127 ? text[..127] : text;
    }

    readonly Dictionary<string, string> saved = new();   // профиль -> SSID в hex
    Process overlay;
    Color state = Color.Gray;
    static readonly Dictionary<Color, string> IconNames = new() { [Color.LimeGreen] = "ok", [Color.Gold] = "noinet", [Color.Red] = "error" };

    void Build(ContextMenuStrip m)
    {
        m.Items.Clear();
        foreach (var line in details.Split('\n')) m.Items.Add(line).Enabled = false;
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Открыть окно", null, (_, _) => OpenMain());
        m.Items.Add("Проверить статус", null, async (_, _) => await Refresh(true));
        toggle = new ToolStripMenuItem();
        toggle.Click += async (_, _) => await Command(state == Color.Gray ? "on" : "off");
        m.Items.Add(toggle); UpdateToggle();
        m.Items.Add("Замер скорости…", null, (_, _) => OpenSpeed());
        var timerItem = m.Items.Add(TimerInfo == null ? "Таймер…" : $"Отменить таймер ({TimerInfo})", null, async (_, _) => await ToggleTimer());
        timerItem.Enabled = state == Color.LimeGreen || state == Color.Gold;
        var limit = DateTime.Now.AddDays(-cfg.RecentDays);
        Sub("Недавние сети", cfg.Recent.Where(r => r.Value > limit && saved.ContainsKey(r.Key)).OrderByDescending(r => r.Value).Select(r => r.Key));
        Sub("Сохранённые сети", saved.Keys.OrderBy(k => k));
        m.Items.Add("Сканировать эфир…", null, (_, _) => OpenScan());
        m.Items.Add("Проверить сохранённые сети…", null, async (_, _) => await CheckSaved());
        var notes = new ToolStripMenuItem("Оверлейные уведомления") { Checked = !cfg.Muted };
        notes.Click += (_, _) => { cfg.Muted = notes.Checked; cfg.Save(); if (cfg.Muted) try { overlay?.Kill(); } catch { } };
        m.Items.Add(notes);
        var auto = new ToolStripMenuItem("Запускать при входе в Windows") { Checked = Desktop.Autostart };
        auto.Click += (_, _) => Desktop.Autostart = !auto.Checked;
        m.Items.Add(auto);
        m.Items.Add("Настройки…", null, (_, _) => OpenMain(1));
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

    void Notify(string title, string text, Dictionary<string, string> test = null, Color? tint = null)
    {
        if (cfg.Muted && test == null) return;
        try { overlay?.Kill(); } catch { }
        try
        {
            lastNotify = DateTime.Now;
            overlay = Core.Overlay(cfg, values, tint ?? state, title, text, test);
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
            hardFails = 0;
            // одиночный сбой проверки интернета не считаем сменой состояния: подтверждаем быстрой повторной проверкой через 3 с
            if (!show && state == Color.LimeGreen && s.State == Color.Gold && lastInfo != null
                && lastInfo.Values.GetValueOrDefault("ssid") == s.Values.GetValueOrDefault("ssid") && ++softFails < cfg.FailConfirm)
            { ScheduleRecheck(); return; }
            softFails = 0;
            saved.Clear(); foreach (var x in s.Saved) saved[x.Key] = x.Value;
            values = s.Values; lastInfo = s;
            if (s.Net != "") { cfg.Recent[s.Net] = DateTime.Now;
                // на диск — только при новой сети или раз в 10 минут: реже запись, меньше риск при обрыве питания
                if (cfg.History.Add(Hex(values["ssid"])) || DateTime.Now - lastSave > TimeSpan.FromMinutes(10)) { cfg.Save(); lastSave = DateTime.Now; } }
            Set(s.State, s.Text);
            if (router.KeyChanged)
            {
                router.KeyChanged = false;
                icon.ShowBalloonTip(5000, "wlan1", "Ключ SSH роутера изменился (принят автоматически)", ToolTipIcon.Warning);
            }
        }
        catch (Exception e)
        {
            if (!show && (state == Color.LimeGreen || state == Color.Gold) && ++hardFails < cfg.FailConfirm) { ScheduleRecheck(); return; }
            values = new(); Set(Color.Red, "Роутер недоступен: " + e.Message);
        }
        finally { gate.Release(); }
        UpdateToggle();
        if (cfg.KeepNet && state == Color.Gold && DateTime.Now - lastKeep > TimeSpan.FromMinutes(5)
            && values.GetValueOrDefault("last_net", "") is { Length: > 0 } keep && System.Text.RegularExpressions.Regex.IsMatch(keep, "^[A-Za-z0-9._-]+$"))
        { lastKeep = DateTime.Now; _ = Command("on " + keep); }
        if (main is { Visible: true, IsDisposed: false }) _ = main.Reload();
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
        SetOp(true, name == "off" ? "Выключение wlan1…" : name == "on" ? "Включение wlan1…" : $"Подключение к {name[3..]}…");
        var from = state;
        var kind = name == "off" ? (from == Color.Gray ? null : "down") : from == Color.Gray ? "up_from_off" : from == Color.Red ? "up_from_error" : from == Color.Gold ? "up_from_noinet" : "switch";
        if (kind != null && cfg.BlinkEnabled) StartBlink(kind, from);
        await gate.WaitAsync();
        string output;
        try { output = await router.Run($"{(name == "off" ? Core.CancelTimer : "")}wlan1 {name} </dev/null >/tmp/wlan1-gui.out 2>&1; tail -n 6 /tmp/wlan1-gui.out", 180); }
        catch (Exception e) { output = e.Message; }
        finally { gate.Release(); }
        StopBlink();
        UpdateToggle();
        await Refresh(false);
        bool ok = name == "off" ? state == Color.Gray : state == Color.LimeGreen || state == Color.Gold;
        if (ok)
        {
            SetOp(false, name == "off" ? "wlan1 выключен" : state == Color.Gold ? "Подключено, но нет интернета или прокси" : "✓ " + Head(details));
            if (DateTime.Now - lastNotify > TimeSpan.FromSeconds(2)) Notify("wlan1", details);
        }
        else
        {
            var err = ShortError(output);
            SetOp(false, err, true, output);
            Notify("wlan1 — ошибка", err, null, Color.Red);
        }
    }

    // строки: номер|сигнал|SSID|канал|ширина|защита|hex
    async Task<List<string[]>> Scan()
    {
        await gate.WaitAsync();
        try
        {
            // скрипт сканирует проходами и доводит начатый проход до конца: подбираем время так, чтобы последний проход закончился ближе к желаемому
            int req = cfg.ScanSeconds;
            if (cfg.ScanPass >= 2) req = (int)((Math.Max(1, (int)Math.Round(cfg.ScanSeconds / cfg.ScanPass)) - 1) * cfg.ScanPass) + 1;
            var (nets, took, passes) = await Core.Scan(router, req);
            if (passes > 0 && took > 0) cfg.ScanPass = Math.Clamp((double)took / passes, 1, 40);
            LastScanInfo = $"на роутере {took} с (проходов: {passes}, скрипту передано {req} с при желаемых {cfg.ScanSeconds} с)";
            if (nets.Count > 0) { UpdateSeen(nets, await Core.Archive(router)); DiscoveryLog.Record(nets, cfg.SeenDays); cfg.ScanCache = nets; cfg.Save(); if (main is { Visible: true, IsDisposed: false }) _ = main.Reload(); }
            return nets;
        }
        finally { gate.Release(); }
    }

    void UpdateSeen(List<string[]> nets, List<SeenNet> archive)
    {
        foreach (var a in archive)
            if (!cfg.Seen.TryGetValue(a.Hex, out var cur) || a.Last > cur.Last) { a.Sec = cur?.Sec ?? "?"; cfg.Seen[a.Hex] = a; }
        foreach (var n in nets)
        {
            var hex = n[6].Trim().ToLowerInvariant(); if (hex == "") continue;
            cfg.Seen[hex] = new SeenNet { Hex = hex, Ssid = n[2], Signal = int.TryParse(n[1], out var sg) ? sg : 0, Channel = n[3], Width = n[4], Sec = n[5], Last = DateTime.Now };
        }
        var limit = DateTime.Now.AddDays(-cfg.SeenDays);
        foreach (var k in cfg.Seen.Where(x => x.Value.Last < limit).Select(x => x.Key).ToList()) cfg.Seen.Remove(k);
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
            pass = ScanForm.AskPassword(net[2], sec == "?");
            if (pass == null) return;
            if ((pass.Length > 0 || sec != "?") && (pass.Length < 8 || pass.Length > 64 || pass.Contains('\n'))) { MessageBox.Show("Пароль WPA: 8–63 символа или 64 hex"); return; }
        }
        await gate.WaitAsync();
        try { name = await Core.SaveProfile(router, saved, net[2], hex, pass); }
        catch (Exception e) { MessageBox.Show(e.Message); return; }
        finally { gate.Release(); }
        await Command("on " + name);
    }

    DateTime lastSave = DateTime.Now;
    SettingsForm main;
    List<NetRow> netCache;
    public string LastScanInfo { get; private set; } = "";
    int softFails, hardFails;
    bool namesSupported;
    DateTime lastKeep = DateTime.MinValue;
    int blinkCount;
    readonly System.Windows.Forms.Timer recheck = new() { Interval = 3000 };
    readonly System.Windows.Forms.Timer blinkTimer = new();
    Icon blinkA, blinkB; int blinkMsA, blinkMsB; bool blinkPhaseA, blinking;

    // ---- моргание значка при переключениях: «из» показывается долго, «в» коротко
    (Color From, Color To) BlinkColors(string kind, Color current) => kind switch
    {
        "up_from_off" => (Color.Gray, Color.LimeGreen),
        "up_from_noinet" => (Color.Gold, Color.LimeGreen),
        "up_from_error" => (Color.Red, Color.LimeGreen),
        "switch" => (Color.LimeGreen, Color.Gray),
        _ => (current == Color.Gold ? Color.Gold : Color.LimeGreen, Color.Gray),
    };
    void StartBlink(string kind, Color current, int? a = null, int? b = null)
    {
        var (from, to) = BlinkColors(kind, current); var ms = cfg.BlinkMs(kind);
        blinkMsA = a ?? ms.A; blinkMsB = b ?? ms.B; blinkA = Colored(from); blinkB = Colored(to);
        blinking = true; blinkPhaseA = true; blinkCount = 0; icon.Icon = blinkA; blinkTimer.Interval = blinkMsA; blinkTimer.Start();
    }
    void StopBlink() { if (!blinking) return; blinkTimer.Stop(); blinking = false; icon.Icon = Colored(state); }
    public async void PreviewBlink(string kind, int a, int b)
    {
        if (blinking) return;
        StartBlink(kind, Color.LimeGreen, a, b);
        await Task.Delay(5000);
        StopBlink();
    }
    void ScheduleRecheck() { recheck.Stop(); recheck.Start(); }
    DateTime lastNotify = DateTime.MinValue;
    public event Action<Op> OpChanged;
    public Op CurrentOp { get; private set; } = new(false, "", false, "");
    void SetOp(bool busy, string text, bool error = false, string details = "") { CurrentOp = new(busy, text, error, details); OpChanged?.Invoke(CurrentOp); }
    public NetRow InfoFor(string hex) => netCache?.FirstOrDefault(r => Hex(r.Ssid) == hex.ToLowerInvariant());
    public List<(string[] Net, DateTime Seen)> SeenNets(HashSet<string> visible) => cfg.Seen.Values.Where(s => !visible.Contains(s.Hex))
        .OrderByDescending(s => s.Last).Select(s => (new[] { "", s.Signal.ToString(), s.Ssid, s.Channel, s.Width, s.Sec, s.Hex }, s.Last)).ToList();
    async Task WarmNets() { try { await LoadNets(); } catch { } }

    static string ShortError(string output)
    {
        var lines = output.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !l.StartsWith("подключаюсь") && !l.StartsWith("(лог")).ToList();
        var first = Core.StripAnsi(lines.FirstOrDefault() ?? "не удалось подключиться");
        int i = first.IndexOf(" ("); if (i > 30) first = first[..i];
        return first.Length > 170 ? first[..170] + "…" : first;
    }
    Info lastInfo;

    void OpenMain(int tab = 0)
    {
        if (main == null || main.IsDisposed) main = new SettingsForm(cfg, TestOverlay, this, Apply);
        main.Show(); main.Activate(); main.ShowTab(tab); _ = main.Reload();
    }

    async Task Apply()
    {
        await gate.WaitAsync();
        try
        {
            try { cfg.Save(); } catch (Exception e) { MessageBox.Show("Не удалось сохранить настройки в папке программы: " + e.Message); }
            icons.Clear();
            router.Dispose(); router = new Router(cfg);
            timer.Interval = cfg.PollSeconds * 1000;
        }
        finally { gate.Release(); }
        await Refresh(true);
    }

    public async Task<List<NetRow>> LoadNets()
    {
        if (lastInfo == null) await Refresh();
        if (lastInfo == null) throw new Exception("Роутер недоступен");
        await gate.WaitAsync();
        try { var (ports, log, meta, namesOk) = await NetData.Load(router); namesSupported = namesOk; return netCache = NetData.Networks(lastInfo, cfg, ports, log, meta); }
        finally { gate.Release(); }
    }

    public string LoadWindow(string key) => cfg.Windows.GetValueOrDefault(key);
    public void SaveWindow(string key, string value) { cfg.Windows[key] = value; try { cfg.Save(); } catch { } }

    public async Task SetTrust(string profile, bool trusted)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(profile, "^[A-Za-z0-9._-]+$")) { MessageBox.Show("Недопустимое имя профиля"); return; }
        await Quiet($"wlan1 {(trusted ? "trust" : "untrust")} {profile} </dev/null >/dev/null 2>&1", $"{profile}: {(trusted ? "доверенная — настоящие MAC и имя" : "обычная — маскировка")} (со следующего подключения)");
        await WarmNets();
        OpChanged?.Invoke(CurrentOp);
        if (main is { Visible: true, IsDisposed: false }) _ = main.Reload();
    }

    public async Task SetName(NetRow r)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(r.Profile, "^[A-Za-z0-9._-]+$")) { MessageBox.Show("Недопустимое имя профиля"); return; }
        if (!namesSupported)
        {
            if (MessageBox.Show("Скрипт wlan1 выбирает имя для DHCP только случайно из names.txt.\n\nЧтобы имя можно было задавать для сети (одинаково из SSH и из этой программы), в /usr/lib/wlan1-lib.sh на роутере нужно изменить одну строку: имя берётся из файла «<сеть>-name.txt» рядом с файлами доверия. Резервная копия: /usr/lib/wlan1-lib.sh.bak-gui. После обновления скрипта через install.sh правку придётся повторить.\n\nВнести правку?",
                "Имя для сети", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string res;
            await gate.WaitAsync();
            try { res = await router.Run(Core.PatchNameScript, 30); } catch (Exception e) { res = e.Message; } finally { gate.Release(); }
            if (!res.Contains("patched")) { MessageBox.Show("Не удалось внести правку: " + res); return; }
            namesSupported = true;
        }
        var name = Dialogs.Prompt($"Имя устройства для сети «{r.Ssid}»", "Имя в DHCP для этой сети (только A–Z, a–z, 0–9 и дефис, до 30 символов). Пусто — случайное из names.txt. Для доверенных сетей используется настоящее имя.", r.Name);
        if (name == null) return;
        if (name != "" && !System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z0-9-]{1,30}$")) { MessageBox.Show("Допустимы только A–Z, a–z, 0–9 и дефис, до 30 символов"); return; }
        await Quiet(Core.SyncDirVar + (name == "" ? $"rm -f \"$d/{r.Profile}-name.txt\"" : $"printf '%s\\n' '{name}' > \"$d/{r.Profile}-name.txt\""),
            name == "" ? $"{r.Ssid}: имя случайное" : $"{r.Ssid}: имя {name} (со следующего подключения)");
        await WarmNets();
        if (main is { Visible: true, IsDisposed: false }) _ = main.Reload();
    }

    public async Task<string> LoadNames()
    {
        await gate.WaitAsync();
        try { return await router.Run(Core.SyncDirVar + "cat \"$d/names.txt\" 2>/dev/null"); }
        finally { gate.Release(); }
    }

    public async Task SaveNames(string text)
    {
        var lines = text.Replace("\r", "").Split('\n');
        var bad = lines.Select((l, i) => (l, n: i + 1)).Where(x => x.l.Trim() != "" && !x.l.TrimStart().StartsWith('#')
            && !System.Text.RegularExpressions.Regex.IsMatch(x.l.Trim().Split(' ', '\t')[0], "^[A-Za-z0-9-]{1,30}$")).Select(x => x.n).ToList();
        if (bad.Count > 0 || lines.Any(l => l.Trim() == "WLAN1_NAMES_END")) { MessageBox.Show("Недопустимые имена в строках: " + string.Join(", ", bad.Take(10)) + "\nДопустимы A–Z, a–z, 0–9 и дефис, до 30 символов."); return; }
        await Quiet(Core.SyncDirVar + $"[ -f \"$d/names.txt\" ] && cp -f \"$d/names.txt\" \"$d/names.txt.bak\"; cat > \"$d/names.txt.tmp\" <<'WLAN1_NAMES_END'\n{string.Join("\n", lines).TrimEnd()}\nWLAN1_NAMES_END\nmv -f \"$d/names.txt.tmp\" \"$d/names.txt\"",
            "Список имён сохранён на роутере (копия names.txt.bak)");
    }

    // Сохранённые сети: видны ли в эфире и с каким качеством сигнала
    public async Task CheckSaved()
    {
        SetOp(true, "Проверка сохранённых сетей: сканирование эфира…");
        List<string[]> nets;
        try { nets = await Scan(); }
        catch (Exception e) { SetOp(false, e.Message, true, e.ToString()); return; }
        List<NetRow> rows;
        try { rows = await LoadNets(); } catch (Exception e) { SetOp(false, e.Message, true, e.ToString()); return; }
        var hidden = (lastInfo?.Values.GetValueOrDefault("hidden") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        var table = new List<(int Rank, string[] Row)>();
        foreach (var r in rows)
        {
            var hex = Hex(r.Ssid);
            var n = nets.FirstOrDefault(x => x[6].Trim().ToLowerInvariant() == hex);
            var seen = cfg.Seen.GetValueOrDefault(hex);
            string status, quality = "—"; int rank;
            if (n != null)
            {
                int sig = int.TryParse(n[1], out var sg) ? sg : -100;
                quality = sig >= -67 ? "хороший" : sig >= -75 ? "средний" : sig >= -82 ? "слабый" : "очень слабый";
                status = sig >= -75 ? "✓ видна" : "⚠ видна, сигнал слабый"; rank = sig >= -75 ? 3 : 1;
            }
            else if (hidden.Contains(r.Profile)) { status = "• скрытая сеть: в эфире не видна (это нормально)"; rank = 2; }
            else { status = seen != null ? $"✗ не видна (последний раз {ScanForm.Ago(seen.Last)})" : "✗ не обнаруживалась ни разу"; rank = 0; }
            table.Add((rank, new[] { r.Ssid, status, n?[1] ?? "—", quality, n?[3] ?? "—", n?[5] ?? "—", r.Trusted == true ? "доверенная" : "нет", r.Last?.ToString("dd.MM.yyyy HH:mm") ?? "—" }));
        }
        SetOp(false, $"✓ Проверено сохранённых сетей: {rows.Count}");
        new TableForm($"Проверка сохранённых сетей ({rows.Count}); хороший сигнал ≥ −67 dBm, слабый < −75 dBm",
            new[] { "Сеть", "Состояние", "dBm", "Качество", "Канал", "Защита", "Доверие", "Последнее подключение" },
            table.OrderBy(t => t.Rank).Select(t => t.Row).ToList()).Show();
    }

    string HexOfNet(string net) => saved.TryGetValue(net, out var v) ? Hex(Core.SsidFromHex(v.Trim('"'))) : Hex(net);

    // История подключений из журнала роутера; шифрование и ширина — из ближайшей по времени записи обнаружения
    public async Task ShowConnections(string ssid, string profile)
    {
        List<HistRow> log;
        await gate.WaitAsync();
        try { log = (await NetData.Load(router)).Log; }
        catch (Exception e) { MessageBox.Show(e.Message); return; }
        finally { gate.Release(); }
        if (ssid != null && profile == null) profile = saved.FirstOrDefault(p => HexOfNet(p.Key) == Hex(ssid)).Key;
        var rows = (ssid == null ? log : log.Where(h => h.Net == ssid || h.Net == profile)).Where(h => h.Time != null).OrderBy(h => h.Time).ToList();
        var since = new Dictionary<string, DateTime>(); var table = new List<string[]>();
        foreach (var h in rows)
        {
            string duration = "";
            if (h.Event == "connected") since[h.Net] = h.Time.Value;
            else if (since.Remove(h.Net, out var t0)) duration = Core.Remaining((long)(h.Time.Value - t0).TotalSeconds);
            var hex = HexOfNet(h.Net);
            var near = DiscoveryLog.For(hex, cfg.SeenDays).LastOrDefault(e => e.Time <= h.Time.Value) ?? DiscoveryLog.For(hex, cfg.SeenDays).FirstOrDefault();
            var seen = cfg.Seen.GetValueOrDefault(hex);
            table.Add(new[] { h.Time.Value.ToString("dd.MM.yyyy HH:mm:ss"), h.Net, h.Event == "connected" ? "подключено" : "отключено", h.Signal, h.Ip,
                near?.Sec ?? seen?.Sec ?? "—", near?.Width ?? seen?.Width ?? "—", near?.Channel ?? seen?.Channel ?? "—", duration });
        }
        table.Reverse();
        new TableForm((ssid == null ? "История подключений" : "История подключений: " + ssid) + (table.Count == 0 ? " — записей нет" : $" ({table.Count})"),
            new[] { "Время", "Сеть", "Событие", "Сигнал", "Внешний IP", "Шифрование", "Ширина, МГц", "Канал", "Длительность" }, table).Show();
        await Task.CompletedTask;
    }

    public Task ShowDiscovery(string ssid, string hex)
    {
        var list = DiscoveryLog.For(hex, cfg.SeenDays);
        var table = list.OrderByDescending(e => e.Time).Select(e => new[] { e.Time.ToString("dd.MM.yyyy HH:mm:ss"), $"{e.Signal} dBm", e.Channel, e.Width, e.Sec }).ToList();
        new TableForm($"История обнаружения: {ssid}" + (table.Count == 0 ? " — записей нет (журнал ведётся со сканов этой версии)" : $" ({table.Count}, хранится {cfg.SeenDays} дн.)"),
            new[] { "Время", "Сигнал", "Канал", "Ширина, МГц", "Шифрование" }, table).Show();
        return Task.CompletedTask;
    }

    public Task Toggle(NetRow r) => Command(r.Active ? "off" : "on " + r.Profile);

    public void OpenScan()
    {
        new ScanForm(this, Scan, Connect, cfg.ScanCache, () => Hex(values.GetValueOrDefault("ssid", "")),
            hex => cfg.History.Contains(hex) || cfg.Recent.Keys.Any(k => saved.GetValueOrDefault(k) == hex), cfg.ScanSeconds).Show();
        _ = WarmNets();
    }

    public void OpenSpeed()
    {
        if (lastInfo == null || state == Color.Gray || state == Color.Red) { MessageBox.Show("Сначала подключитесь к сети", "Замер скорости"); return; }
        new SpeedForm(async (pc, rt, report) =>
        {
            await gate.WaitAsync(); UpdateToggle();
            try { await Speed.Run(router, cfg.SpeedProxy.Trim(), pc, rt, report); }
            finally { gate.Release(); UpdateToggle(); }
        }).Show();
    }

    async Task Quiet(string script, string what, int timeout = 60, bool blinkDown = false)
    {
        SetOp(true, what + "…");
        if (blinkDown && cfg.BlinkEnabled && (state == Color.LimeGreen || state == Color.Gold)) StartBlink("down", state);
        await gate.WaitAsync(); UpdateToggle();
        string error = null;
        try { await router.Run(script, timeout); }
        catch (Exception e) { error = e.Message; }
        finally { gate.Release(); }
        StopBlink();
        await Refresh(false);
        if (error == null) SetOp(false, "✓ " + what); else SetOp(false, error, true, error);
    }

    public string TimerInfo => lastInfo != null && lastInfo.Values.TryGetValue("timer", out var t) && t != "" ? t : null;
    public Task PowerOff() => Command("off");
    public Task Disconnect() => Quiet(Core.CancelTimer + Core.DisconnectKeepUp, "Отключение от сети", 60, true);
    public async Task ToggleTimer()
    {
        if (TimerInfo != null) { await Quiet(Core.CancelTimer, "Отмена таймера"); return; }
        var sec = TimerForm.Ask();
        if (sec > 0) await Quiet(Core.SetTimer(sec), "Установка таймера");
    }
    public async Task Check()
    {
        var form = new ResultForm("Проверка подключения"); form.Show();
        form.Append("Проверка запущена, это может занять до минуты…\n\n");
        await gate.WaitAsync(); UpdateToggle();
        try
        {
            foreach (var (title, cmd) in Core.CheckSteps)
            {
                form.Append($"== {title} ==\n");
                try { var t = Core.StripAnsi(await router.Run(cmd, 90)).Trim(); form.Append((t == "" ? "(нет данных)" : t) + "\n\n"); }
                catch (Exception e) { form.Append("ошибка: " + e.Message + "\n\n"); }
            }
        }
        finally { gate.Release(); UpdateToggle(); }
        form.Append("Готово.");
    }

    // Один пункт «Включить / Выключить»: текст по последнему опросу, обновляется при открытии меню
    ToolStripMenuItem toggle;
    void UpdateToggle()
    {
        if (toggle == null) return;
        bool busy = gate.CurrentCount == 0;
        toggle.Enabled = !busy && state != Color.Red && lastInfo != null;
        toggle.Text = busy ? "Выполняется…" : state == Color.Red ? "Роутер недоступен" : lastInfo == null ? "Проверка…"
            : state == Color.Gray ? "Включить wlan1" : "Выключить wlan1";
    }
}
