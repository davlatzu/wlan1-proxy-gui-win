class SettingsForm : Form
{
    static readonly (string Key, string Text)[] Flags = {
        ("title","Заголовок (шаблон)"), ("text","Текст (шаблон)"), ("width","Ширина, px"), ("height","Высота, px (максимум при автовысоте)"), ("auto-height","Автовысота по тексту (по умолчанию да)"), ("line-height","Высота строки для автовысоты, px (по умолчанию по размеру шрифта)"),
        ("corner","Угол: top-left, top-right, bottom-left, bottom-right, center"), ("x","X, px"), ("y","Y, px"),
        ("margin","Отступ от края, px"), ("padding","Внутренний отступ, px"), ("corner-radius","Скругление углов, px"),
        ("bg-color","Цвет фона"), ("text-color","Цвет текста"), ("title-color","Цвет заголовка (пусто = по состоянию)"),
        ("opacity","Непрозрачность 0–100"), ("font-family","Шрифт"), ("title-font-family","Шрифт заголовка"),
        ("font-size","Размер шрифта"), ("title-font-size","Размер заголовка"), ("bold-title","Жирный заголовок (да)"),
        ("image","Картинка, путь"), ("image-pos","top, bottom, left, right, wrap-left, wrap-right, title-left, title-right"),
        ("image-width","Ширина картинки"), ("image-height","Высота картинки"), ("image-action","Действие по клику на картинку"),
        ("timeout","Скрывать через, с (0 = никогда)"), ("no-click-close","Не закрывать кликом (да)"),
        ("keep-open","Не закрывать после ссылки (да)"), ("steal-focus","Забирать фокус (да)"),
        ("debug","Подробный лог Overlay (да)"), ("config","INI-файл Overlay") };
    static readonly Dictionary<string, string[]> Choices = new()
    {
        ["auto-height"] = new[] { "да", "нет" },
        ["corner"] = new[] { "top-left", "top-right", "bottom-left", "bottom-right", "center" },
        ["image-pos"] = new[] { "top", "bottom", "left", "right", "wrap-left", "wrap-right", "title-left", "title-right" },
    };
    static readonly Dictionary<string, (int Min, int Max)> Ranges = new()
    {
        ["width"] = (150, 1200), ["height"] = (80, 800), ["x"] = (-5000, 20000), ["y"] = (-5000, 20000), ["margin"] = (0, 500),
        ["padding"] = (0, 200), ["corner-radius"] = (0, 100), ["opacity"] = (0, 100), ["font-size"] = (6, 96), ["title-font-size"] = (6, 120),
        ["image-width"] = (0, 2000), ["image-height"] = (0, 2000), ["timeout"] = (0, 3600), ["line-height"] = (10, 60),
    };
    // что происходит при пустом значении (с учётом поведения программы)
    static readonly Dictionary<string, string> Defaults = new()
    {
        ["title"] = "заголовок статуса", ["text"] = "текст статуса", ["width"] = "400", ["height"] = "220", ["auto-height"] = "да", ["line-height"] = "по размеру шрифта",
        ["corner"] = "bottom-right", ["x"] = "не задан", ["y"] = "не задан", ["margin"] = "20", ["padding"] = "16", ["corner-radius"] = "0",
        ["bg-color"] = "#1e1e1e", ["text-color"] = "#ffffff", ["title-color"] = "цвет состояния", ["opacity"] = "85",
        ["font-family"] = "Segoe UI", ["title-font-family"] = "как у текста", ["font-size"] = "14", ["title-font-size"] = "20", ["bold-title"] = "нет",
        ["image"] = "нет", ["image-pos"] = "top", ["image-width"] = "0 (оригинал)", ["image-height"] = "0 (оригинал)", ["image-action"] = "нет",
        ["timeout"] = "0 (не закрывать)", ["no-click-close"] = "нет", ["keep-open"] = "нет", ["steal-focus"] = "нет", ["debug"] = "нет", ["config"] = "нет",
    };
    static readonly Dictionary<string, string> Details = new()
    {
        ["title"] = "Заголовок оверлея. Поддерживает теги <b> <i> <u> <color=…> <size=…> <br> и подстановки {state} {ssid} {signal} {ip} {extip} {router} {proxy}.",
        ["text"] = "Основной текст. Теги и подстановки те же, что у заголовка; {text} — полный статус.",
        ["width"] = "Ширина окна в пикселях.", ["height"] = "Высота окна. При включённой автовысоте это максимум, окно подгоняется под текст.",
        ["auto-height"] = "Подгонять высоту окна под количество строк. Нет — всегда фиксированная высота.",
        ["line-height"] = "Высота одной строки для расчёта автовысоты. Если окно обрезает текст — увеличьте, если пустое место — уменьшите.",
        ["corner"] = "Угол экрана. Окно поднимается над панелью задач. Если заданы x и y, угол игнорируется.",
        ["x"] = "Точная координата X от левого края экрана (вместе с y отключает corner).", ["y"] = "Точная координата Y от верхнего края экрана.",
        ["margin"] = "Отступ от края экрана при выборе угла.", ["padding"] = "Внутренний отступ содержимого окна.", ["corner-radius"] = "Радиус скругления углов, 0 — острые.",
        ["bg-color"] = "Цвет фона: #RRGGBB (можно #RRGGBBAA).", ["text-color"] = "Цвет основного текста.", ["title-color"] = "Цвет заголовка. Пусто — цвет текущего состояния (зелёный, жёлтый, серый, красный).",
        ["opacity"] = "Прозрачность окна: 100 — непрозрачно.", ["font-family"] = "Шрифт основного текста. Кнопка «Шрифт» откроет системное окно выбора.",
        ["title-font-family"] = "Шрифт заголовка. Пусто — как у основного текста.", ["font-size"] = "Размер основного текста в пунктах.", ["title-font-size"] = "Размер заголовка в пунктах.",
        ["bold-title"] = "Жирный заголовок.", ["image"] = "Путь к картинке (png, jpg, bmp, gif, в том числе анимированный).",
        ["image-pos"] = "Где показывать картинку: над текстом, под, слева, справа, с обтеканием или в строке заголовка.",
        ["image-width"] = "Принудительная ширина картинки, 0 — как в файле.", ["image-height"] = "Принудительная высота картинки, 0 — как в файле.",
        ["image-action"] = "Действие по клику на картинку: адрес сайта, файл или cmd:команда.",
        ["timeout"] = "Через сколько секунд оверлей закрывается сам, 0 — не закрывать.", ["no-click-close"] = "Не закрывать оверлей кликом по нему.",
        ["keep-open"] = "Не закрывать оверлей после клика по ссылке или картинке.", ["steal-focus"] = "Разрешить оверлею забирать фокус ввода (по умолчанию запрещено, чтобы не мешать печати).",
        ["debug"] = "Писать подробный лог Overlay.exe в overlay_debug.log.", ["config"] = "Путь к INI-файлу Overlay; параметры выше его переопределяют.",
    };
    static string DefLabel(string key) => $"(по умолчанию: {Defaults.GetValueOrDefault(key, "—")})";
    static bool IsDefLabel(string v) => v.StartsWith("(по умолчанию");
    public static readonly string[] Switches = { "bold-title", "no-click-close", "keep-open", "steal-focus", "debug" };

    TabControl tabs;
    Func<Task> reload = () => Task.CompletedTask;
    public Task Reload() => reload();
    public void ShowTab(int i) { if (i < tabs.TabPages.Count) tabs.SelectedIndex = i; }

    static void OnlyDigits(object sender, KeyPressEventArgs k)
    {
        bool minus = (sender as Control)?.Tag is true && k.KeyChar == '-';
        if (!char.IsControl(k.KeyChar) && !char.IsDigit(k.KeyChar) && !minus) k.Handled = true;
    }

    public SettingsForm(Settings cfg, Action<Dictionary<string, string>> testOverlay, IHost host, Func<Task> onSave)
    {
        Text = "wlan1 — настройки"; Width = 640; Height = 560; StartPosition = FormStartPosition.CenterScreen;
        tabs = new TabControl { Dock = DockStyle.Fill };
        TableLayoutPanel Page(string name)
        {
            var page = new TabPage(name); tabs.TabPages.Add(page);
            var p = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoScroll = true };
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); page.Controls.Add(p); return p;
        }
        T Add<T>(TableLayoutPanel to, string label, T c) where T : Control
        {
            to.Controls.Add(new Label { Text = label, AutoSize = true });
            c.Dock = DockStyle.Top; to.Controls.Add(c); return c;
        }
        NumericUpDown Num(TableLayoutPanel to, string label, int value, int min, int max) =>
            Add(to, label, new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max) });

        // ---- первая вкладка: список сетей
        var tabNets = new TabPage("Сети"); tabs.TabPages.Add(tabNets);
        var table = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
        foreach (var (c, w) in new[] { ("", 25), ("Сеть", 150), ("Порт", 50), ("Сигнал", 50), ("Доверие", 80), ("Имя в DHCP", 100), ("Личность в сети (последняя)", 210), ("Последнее подключение", 120) })
            table.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = c, FillWeight = w, SortMode = DataGridViewColumnSortMode.NotSortable });
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(4) };
        Button Btn(string t) { var b = new Button { Text = t, AutoSize = true }; bar.Controls.Add(b); return b; }
        var bReload = Btn("Обновить"); var bScan = Btn("Сканировать эфир…"); var bHist = Btn("Вся история…"); var bCheck = Btn("Проверить сохранённые");
        tabNets.Controls.Add(table); tabNets.Controls.Add(bar);

        async Task ShowHistory(NetRow r) => await host.ShowConnections(r?.Ssid, r?.Profile);
        reload = async () =>
        {
            List<NetRow> rows;
            try { rows = await host.LoadNets(); } catch (Exception e) { Text = "wlan1 — " + e.Message; return; }
            Text = "wlan1";
            table.Rows.Clear();
            foreach (var r in rows)
            {
                var i = table.Rows.Add(r.Active ? "✓" : "", r.Ssid, r.Port, r.Signal == "" ? "—" : r.Signal, r.Trusted == true ? "доверенная" : r.Trusted == false ? "нет" : "—", r.Trusted == true ? "настоящее" : r.Name is null or "" ? "случайное" : r.Name, r.Identity is null or "" ? "—" : r.Identity, r.Last?.ToString("dd.MM.yyyy HH:mm") ?? "—");
                table.Rows[i].Tag = r;
                if (r.Active) { table.Rows[i].DefaultCellStyle.BackColor = Color.FromArgb(200, 240, 200); table.Rows[i].DefaultCellStyle.Font = new Font(table.Font, FontStyle.Bold); }
            }
            table.ClearSelection();
        };
        bReload.Click += async (_, _) => await reload();
        bScan.Click += (_, _) => host.OpenScan();
        bCheck.Click += async (_, _) => await host.CheckSaved();
        bHist.Click += async (_, _) => await ShowHistory(null);
        table.CellDoubleClick += async (_, e) =>
        {
            if (e.RowIndex >= 0 && table.Rows[e.RowIndex].Tag is NetRow r && !r.Active) await host.Toggle(r);
        };
        table.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            var h = table.HitTest(e.X, e.Y);
            if (h.RowIndex >= 0) { table.ClearSelection(); table.Rows[h.RowIndex].Selected = true; table.CurrentCell = table.Rows[h.RowIndex].Cells[1]; }
        };
        var menu = new ContextMenuStrip(); table.ContextMenuStrip = menu;
        menu.Opening += (_, e) =>
        {
            menu.Items.Clear();
            if (table.CurrentRow?.Tag is not NetRow r || !table.CurrentRow.Selected) { e.Cancel = true; return; }
            if (!r.Active) menu.Items.Add("Подключиться", null, async (_, _) => await host.Toggle(r));
            else
            {
                menu.Items.Add("Проверить подключение…", null, async (_, _) => await host.Check());
                menu.Items.Add("Замер скорости…", null, (_, _) => host.OpenSpeed());
                menu.Items.Add(host.TimerInfo == null ? "Таймер…" : $"Отменить таймер (осталось {host.TimerInfo})", null, async (_, _) => await host.ToggleTimer());
                menu.Items.Add("Отключиться от сети (wlan1 остаётся включён)", null, async (_, _) => await host.Disconnect());
                menu.Items.Add("Выключить wlan1 (интерфейс опускается)", null, async (_, _) => await host.PowerOff());
            }
            menu.Items.Add(r.Trusted == true ? "Убрать из доверенных (маскировка)" : "Сделать доверенной (настоящие MAC и имя)", null, async (_, _) => await host.SetTrust(r.Profile, r.Trusted != true));
            menu.Items.Add("Имя устройства для этой сети…", null, async (_, _) => await host.SetName(r));
            menu.Items.Add("История подключений…", null, async (_, _) => await ShowHistory(r));
            menu.Items.Add("История обнаружения…", null, async (_, _) => await host.ShowDiscovery(r.Ssid, Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(r.Ssid)).ToLowerInvariant()));
        };
        tabs.SelectedIndexChanged += async (_, _) => { if (tabs.SelectedIndex == 0) await reload(); };
        Shown += async (_, _) => await reload();
        WinPos.Track(this, host, "main");

        var main = Page("Подключение");
        var user = Add(main, "Логин", new TextBox { Text = cfg.User });
        var pass = Add(main, "Пароль", new TextBox { Text = cfg.Password, UseSystemPasswordChar = true });
        var addr = Add(main, "Адреса: хост:порт [socks5://логин:пароль@хост:порт]",
            new TextBox { Multiline = true, Height = 100, ScrollBars = ScrollBars.Vertical, Text = cfg.Addresses.Replace("\r", "").Replace("\n", Environment.NewLine) });
        var poll = Num(main, "Мониторинг раз в, секунд", cfg.PollSeconds, 5, 3600);
        var days = Num(main, "Помнить недавние сети, дней", cfg.RecentDays, 1, 365);
        var failConfirm = Num(main, "Подтверждать пропажу интернета, проверок подряд (по умолчанию 2; повтор через 3 с, чтобы одиночный сбой не мигал)", cfg.FailConfirm, 1, 5);
        var scanSecs = Num(main, "Время сканирования эфира, секунд (по умолчанию 10; скрипт доводит начатый проход до конца, фактически дольше)", cfg.ScanSeconds, 3, 120);
        var keepNet = Add(main, "", new CheckBox { Text = "Держать сеть: при подтверждённой пропаже интернета переподключаться автоматически (не чаще раза в 5 минут)", Checked = cfg.KeepNet, AutoSize = true });
        var seenDays = Num(main, "Хранить ранее обнаруженные сети, дней (по умолчанию 30)", cfg.SeenDays, 1, 365);

        var showAtStart = Add(main, "", new CheckBox { Text = "Открывать это окно при запуске программы", Checked = cfg.ShowWindow });
        var speedProxy = Add(main, "Прокси для замера скорости с компьютера, хост:порт (пусто = адрес роутера:10800)", new TextBox { Text = cfg.SpeedProxy });
        var test = Add(main, "", new Button { Text = "Проверить подключение", Height = 32 });
        test.Click += async (_, _) =>
        {
            test.Enabled = false;
            var draft = new Settings { User = user.Text, Password = pass.Text, Addresses = addr.Text, NoSave = true };
            try { MessageBox.Show(await Router.Test(draft), "Проверка подключения"); }
            catch (Exception e) { MessageBox.Show(e.Message); }
            test.Enabled = true;
        };

        var ov = Page("Оверлей");
        var on = Add(ov, "", new CheckBox { Text = "Использовать Overlay.exe", Checked = cfg.Overlay });
        var always = Add(ov, "", new CheckBox { Text = "Показывать и запускать команды при каждом опросе", Checked = cfg.OverlayAlways });
        var grid = new DataGridView { Height = 300, AllowUserToAddRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
        grid.Columns.Add("k", "Параметр"); grid.Columns.Add("d", "Описание"); grid.Columns.Add("v", "Значение");
        grid.Columns[0].ReadOnly = grid.Columns[1].ReadOnly = true;
        grid.Columns[1].FillWeight = 180;
        grid.Columns.Add(new DataGridViewButtonColumn { HeaderText = "Выбор", FillWeight = 50 });
        foreach (var (k, t) in Flags)
        {
            var row = grid.Rows[grid.Rows.Add(k, t, cfg.OverlayParams.GetValueOrDefault(k, ""))];
            if (Choices.ContainsKey(k) || Switches.Contains(k))
            {
                var items = (Choices.TryGetValue(k, out var ch) ? ch : new[] { "да" }).Prepend(DefLabel(k)).ToArray();
                var cell = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat };
                cell.Items.AddRange(items); row.Cells[2] = cell;
                var cur = cfg.OverlayParams.GetValueOrDefault(k, "");
                if (Switches.Contains(k) && cur is "true" or "1") cur = "да";
                cell.Value = items.Contains(cur) && cur != "" ? cur : DefLabel(k);
            }
            if (k.EndsWith("-color") || k.EndsWith("font-family") || k is "image" or "config") row.Cells[3].Value = k.EndsWith("-color") ? "Палитра" : k.EndsWith("font-family") ? "Шрифт" : "Файл";
            else row.Cells[3] = new DataGridViewTextBoxCell();
            if (row.Cells[3] is DataGridViewTextBoxCell) row.Cells[3].ReadOnly = true;
        }
        void Set(string key, string value)
        {
            var cell = grid.Rows.Cast<DataGridViewRow>().First(r => (string)r.Cells[0].Value == key).Cells[2];
            cell.Value = value == "" && cell is DataGridViewComboBoxCell ? DefLabel(key) : value;
        }
        grid.CellContentClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 3 || grid.Rows[e.RowIndex].Cells[3] is not DataGridViewButtonCell) return;
            grid.EndEdit();
            var key = (string)grid.Rows[e.RowIndex].Cells[0].Value;
            var value = grid.Rows[e.RowIndex].Cells[2].Value as string ?? "";
            if (key is "image" or "config")
            {
                using var d = new OpenFileDialog { Filter = key == "image" ? "Изображения|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico|Все файлы|*.*" : "INI|*.ini|Все файлы|*.*" };
                if (d.ShowDialog() == DialogResult.OK) Set(key, d.FileName);
            }
            else if (key.EndsWith("-color"))
            {
                using var d = new ColorDialog { FullOpen = true };
                try { d.Color = ColorTranslator.FromHtml(value); } catch { }
                if (d.ShowDialog() == DialogResult.OK) Set(key, $"#{d.Color.R:x2}{d.Color.G:x2}{d.Color.B:x2}");
            }
            else
            {
                using var d = new FontDialog { ShowEffects = false };
                if (value != "") d.Font = new Font(value, 14);
                if (d.ShowDialog() != DialogResult.OK) return;
                bool title = key.StartsWith("title");
                Set(key, d.Font.FontFamily.Name);
                Set(title ? "title-font-size" : "font-size", ((int)Math.Round(d.Font.SizeInPoints)).ToString());
                if (title) Set("bold-title", d.Font.Bold ? "да" : "");
            }
        };
        Add(ov, "Двойной клик по названию или описанию параметра возвращает значение по умолчанию", grid);
        var defaults = new Settings().OverlayParams;
        grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex > 1) return;
            grid.EndEdit();
            grid.Rows[e.RowIndex].Cells[2].Value = defaults.GetValueOrDefault((string)grid.Rows[e.RowIndex].Cells[0].Value, "");
        };
        grid.DataError += (_, e) => e.ThrowException = false;
        grid.Columns[1].FillWeight = 230; grid.Columns[3].FillWeight = 45;
        grid.CellFormatting += (_, e) =>
        {
            if (e.ColumnIndex != 2 || e.RowIndex < 0 || grid.Rows[e.RowIndex].Cells[2] is not DataGridViewTextBoxCell || !string.IsNullOrEmpty(e.Value as string)) return;
            e.Value = "по умолчанию: " + Defaults.GetValueOrDefault((string)grid.Rows[e.RowIndex].Cells[0].Value, "—");
            e.CellStyle.ForeColor = Color.Gray; e.CellStyle.Font = new Font(grid.Font, FontStyle.Italic); e.FormattingApplied = true;
        };
        grid.CellToolTipTextNeeded += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            var key = (string)grid.Rows[e.RowIndex].Cells[0].Value;
            var limit = Ranges.TryGetValue(key, out var r) ? $"целое число от {r.Min} до {r.Max}" : Choices.TryGetValue(key, out var ch) ? string.Join(", ", ch) :
                Switches.Contains(key) ? "да или по умолчанию" : key.EndsWith("-color") ? "#RRGGBB или #RRGGBBAA" : "любой текст";
            e.ToolTipText = $"{key}\n{Details.GetValueOrDefault(key, "")}\n\nПо умолчанию: {Defaults.GetValueOrDefault(key, "—")}\nДопустимо: {limit}\nДвойной клик по названию — вернуть значение по умолчанию.";
        };
        grid.CellValidating += (_, e) =>
        {
            // проверяем только то, что пользователь вводит; серая подсказка «по умолчанию: …» — не значение
            if (e.ColumnIndex != 2 || e.RowIndex < 0 || !grid.IsCurrentCellInEditMode) return;
            var key = (string)grid.Rows[e.RowIndex].Cells[0].Value; var text = e.FormattedValue as string ?? "";
            if (text.StartsWith("по умолчанию")) return;
            string err = null;
            if (text == "") { }
            else if (Ranges.TryGetValue(key, out var r)) { if (!int.TryParse(text, out var n) || n < r.Min || n > r.Max) err = $"Допустимо целое число от {r.Min} до {r.Max}"; }
            else if (key.EndsWith("-color") && !System.Text.RegularExpressions.Regex.IsMatch(text, "^#[0-9a-fA-F]{6}([0-9a-fA-F]{2})?$")) err = "Цвет в формате #RRGGBB";
            if (err != null) { e.Cancel = true; MessageBox.Show(err + "\n(Esc — отменить ввод)", key); }
        };
        grid.EditingControlShowing += (_, e) =>
        {
            if (e.Control is not TextBox tb) return;
            var key = grid.CurrentRow == null ? "" : (string)grid.CurrentRow.Cells[0].Value;
            if (tb.Text.StartsWith("по умолчанию: ")) tb.Text = "";
            tb.KeyPress -= OnlyDigits; tb.Tag = Ranges.TryGetValue(key, out var r) ? r.Min < 0 : null;
            if (Ranges.ContainsKey(key)) tb.KeyPress += OnlyDigits;
        };
        Dictionary<string, string> Params()
        {
            grid.EndEdit();
            return grid.Rows.Cast<DataGridViewRow>()
                .Select(r => (K: (string)r.Cells[0].Value, V: (r.Cells[2].Value as string ?? "").Trim()))
                .Select(p => (p.K, V: IsDefLabel(p.V) ? "" : p.V))
                .Where(p => p.V != "").ToDictionary(p => p.K, p => p.V);
        }
        var show = Add(ov, "", new Button { Text = "Проверить оверлей (40 секунд, закрывается кликом)", Height = 32 });
        show.Click += (_, _) => testOverlay(Params());

        var bl = Page("Моргание");
        var blinkOn = Add(bl, "", new CheckBox { Text = "Мигать значком в трее при переключениях", Checked = cfg.BlinkEnabled });
        Add(bl, "", new Label { AutoSize = true, Text = "Значок «из» показывается первое число миллисекунд, затем значок «в» второе число, и так по кругу, пока идёт операция.\nДолгий показ — текущее состояние, короткий — куда идёт переключение." });
        var blinkBoxes = new Dictionary<string, (NumericUpDown A, NumericUpDown B)>();
        foreach (var (key, title) in Settings.BlinkKinds)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            var (ma, mb) = cfg.BlinkMs(key);
            var na = new NumericUpDown { Minimum = 100, Maximum = 5000, Increment = 50, Value = ma, Width = 70 };
            var nb = new NumericUpDown { Minimum = 100, Maximum = 5000, Increment = 50, Value = mb, Width = 70 };
            var preview = new Button { Text = "Показать", AutoSize = true };
            preview.Click += (_, _) => host.PreviewBlink(key, (int)na.Value, (int)nb.Value);
            row.Controls.Add(new Label { Text = title, Width = 380, Height = 24, TextAlign = ContentAlignment.MiddleLeft });
            row.Controls.AddRange(new Control[] { na, nb, preview });
            bl.Controls.Add(row); blinkBoxes[key] = (na, nb);
        }
        var cycles = Num(bl, "Количество морганий (0 — моргать, пока идёт операция)", cfg.BlinkCycles, 0, 50);
        var iconsDir = Add(bl, "Папка с иконками (пусто = папка icons рядом с программой). Имена файлов: ok.png, noinet.png, off.png, error.png", new TextBox { Text = cfg.IconsDir });
        var browse = Add(bl, "", new Button { Text = "Выбрать папку…", Height = 28 });
        browse.Click += (_, _) => { using var d = new FolderBrowserDialog(); if (d.ShowDialog() == DialogResult.OK) iconsDir.Text = d.SelectedPath; };

        var nm = Page("Имена на роутере");
        Add(nm, "", new Label { AutoSize = true, Text = "Случайные имена для недоверенных сетей — файл names.txt на роутере (один и тот же из SSH и из этой программы).\nОдно имя в строке: A–Z, a–z, 0–9 и дефис, до 30 символов; строки с # — комментарии.\nИмя для конкретной сети задаётся правым кликом в списке сетей." });
        var namesBox = Add(nm, "", new TextBox { Multiline = true, Height = 280, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 10) });
        var nBar = new FlowLayoutPanel { AutoSize = true };
        var nLoad = new Button { Text = "Загрузить с роутера", AutoSize = true }; var nSave = new Button { Text = "Сохранить на роутер", AutoSize = true };
        nBar.Controls.AddRange(new Control[] { nLoad, nSave }); nm.Controls.Add(nBar);
        nLoad.Click += async (_, _) => { try { namesBox.Text = (await host.LoadNames()).Replace("\r", "").Replace("\n", Environment.NewLine); } catch (Exception e) { MessageBox.Show(e.Message); } };
        nSave.Click += async (_, _) => await host.SaveNames(namesBox.Text);
        tabs.SelectedIndexChanged += (_, _) => { if (tabs.SelectedTab == nm.Parent && namesBox.Text == "") nLoad.PerformClick(); };

        var cmd = Page("Команды");
        Add(cmd, "", new Label { AutoSize = true, Text = "Команда CMD для каждого состояния (пусто = ничего).\nПодстановки: {state} {ssid} {signal} {ip} {extip} {router} {proxy} {text}" });
        var boxes = new Dictionary<string, TextBox>();
        foreach (var (k, t) in new[] { ("ok", "Интернет есть"), ("noinet", "Включено, но нет интернета или прокси"), ("off", "Выключено"), ("error", "Роутер недоступен") })
            boxes[k] = Add(cmd, t, new TextBox { Text = cfg.Commands.GetValueOrDefault(k, "") });

        var help = Add(cmd, "Управление программой из CMD, BAT и других программ", new TextBox { Multiline = true, ReadOnly = true, Height = 220, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9), Text = Cli.Help.ReplaceLineEndings() });
        var copy = Add(cmd, "", new Button { Text = "Копировать всю справку", Height = 30 });
        copy.Click += (_, _) => Clipboard.SetText(help.Text);

        var save = new Button { Text = "Сохранить", Dock = DockStyle.Fill };
        var opBar = new StatusBar { Dock = DockStyle.Fill }; opBar.Set(host.CurrentOp);
        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 66, ColumnCount = 1, RowCount = 2 };
        bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 30)); bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        bottom.Controls.Add(opBar, 0, 0); bottom.Controls.Add(save, 0, 1);
        Controls.Add(tabs); Controls.Add(bottom);
        Action<Op> onOp = o => { if (!IsDisposed) opBar.Set(o); };
        host.OpChanged += onOp; Disposed += (_, _) => host.OpChanged -= onOp;
        var version = new LinkLabel { Text = "v" + typeof(SettingsForm).Assembly.GetName().Version.ToString(3), AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        Controls.Add(version); version.BringToFront();
        Load += (_, _) => version.Location = new Point(ClientSize.Width - version.Width - 8, 4);
        version.LinkClicked += (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/davlatzu/wlan1-proxy-gui-win") { UseShellExecute = true });
        FormClosing += (_, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };
        save.Click += async (_, _) =>
        {
            cfg.ShowWindow = showAtStart.Checked; cfg.ScanSeconds = (int)scanSecs.Value; cfg.FailConfirm = (int)failConfirm.Value; cfg.KeepNet = keepNet.Checked; cfg.SeenDays = (int)seenDays.Value; cfg.SpeedProxy = speedProxy.Text.Trim();
            cfg.BlinkEnabled = blinkOn.Checked; cfg.BlinkCycles = (int)cycles.Value; cfg.IconsDir = iconsDir.Text.Trim();
            cfg.Blink = blinkBoxes.ToDictionary(b => b.Key, b => $"{(int)b.Value.A.Value},{(int)b.Value.B.Value}");
            cfg.User = user.Text; cfg.Password = pass.Text; cfg.Addresses = addr.Text;
            cfg.PollSeconds = (int)poll.Value; cfg.RecentDays = (int)days.Value;
            cfg.Overlay = on.Checked; cfg.OverlayAlways = always.Checked;
            cfg.OverlayParams = Params();
            cfg.Commands = boxes.ToDictionary(b => b.Key, b => b.Value.Text.Trim());
            save.Enabled = false;
            await onSave();
            save.Text = "Сохранено ✓"; await Task.Delay(1500); save.Text = "Сохранить"; save.Enabled = true;
        };
    }
}
