using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

public record Info(Color State, string Text, Dictionary<string, string> Values, Dictionary<string, string> Saved, string Net);

static class Core
{
    public const string CancelTimer = "kill $(cat /tmp/wlan1-gui.timer.pid 2>/dev/null) 2>/dev/null; rm -f /tmp/wlan1-gui.timer.pid /tmp/wlan1-gui.timer.end; ";
    public static string SetTimer(int sec) => CancelTimer + $"nohup sh -c 'sleep {sec}; wlan1 off </dev/null >/dev/null 2>&1; rm -f /tmp/wlan1-gui.timer.pid /tmp/wlan1-gui.timer.end' >/dev/null 2>&1 & echo $! > /tmp/wlan1-gui.timer.pid; echo $(( $(date +%s) + {sec} )) > /tmp/wlan1-gui.timer.end";
    public const string SyncDirVar = """d=$(grep -m1 '^SYNC_DIR=' /usr/lib/wlan1-lib.sh | cut -d= -f2- | sed 's/[[:space:]]*#.*//' | tr -d "\"'"); """;
    // поддержка имени для сети: одна правка в lib; имя берётся из файла <сеть>-name.txt рядом с файлами доверия
    public const string PatchNameScript = """
        f=/usr/lib/wlan1-lib.sh
        grep -qF -- '-name.txt' "$f" && { echo patched; exit 0; }
        [ -f "$f.bak-gui" ] || cp "$f" "$f.bak-gui"
        sed -i 's#HN=$(pick_hostname); VEND="$DHCP_VENDOR"; MODE="маскировка"#HN=$(head -n1 "$SYNC_DIR/$1-name.txt" 2>/dev/null | tr -d "\\r" | tr -cd "A-Za-z0-9-" | cut -c1-30); [ -n "$HN" ] || HN=$(pick_hostname); VEND="$DHCP_VENDOR"; MODE="маскировка"#' "$f"
        grep -qF -- '-name.txt' "$f" && echo patched || echo failed
        """;
    public const string DisconnectKeepUp = "wlan1 off </dev/null >/dev/null 2>&1; ip link set wlan1 up";
    public static readonly (string Title, string Cmd)[] CheckSteps =
    {
        ("Адрес wlan1", "ip -4 -o addr show dev wlan1 | awk '{print $4}'"),
        ("MAC wlan1", "cat /sys/class/net/wlan1/address"),
        ("Маскировка имени и MAC (последняя запись ID в журнале)", "wlan1 log 200 </dev/null 2>/dev/null | grep -E '[[:space:]]ID[[:space:]]' | tail -n 1"),
        ("Интернет: 1.1.1.1", "wlan1 test 1.1.1.1 </dev/null 2>&1 | tail -n 6"),
        ("Интернет: google.com", "wlan1 test google.com </dev/null 2>&1 | tail -n 6"),
    };
    public static string StripAnsi(string t) => Regex.Replace(t, "\x1B\\[[0-9;]*[A-Za-z]", "");
    public static string Remaining(long sec) => sec >= 86400 ? $"{sec / 86400} д {sec % 86400 / 3600} ч" : sec >= 3600 ? $"{sec / 3600} ч {sec % 3600 / 60} мин" : sec >= 60 ? $"{sec / 60} мин {sec % 60} с" : $"{sec} с";
    public const string Signal = "wlan1-proxy-gui-refresh";
    // Лёгкий опрос: на роутер ничего устанавливать не нужно
    public const string StatusScript = """
        command -v wlan1 >/dev/null || { echo missing=1; exit; }
        l=$(iw dev wlan1 link 2>/dev/null)
        printf 'ssid=%b\n' "$(echo "$l" | sed -n 's/^[[:space:]]*SSID: //p')"
        echo "net=$(cat /etc/wlan1/.last 2>/dev/null)"
        for f in /etc/wlan1/*.conf; do [ -f "$f" ] && echo "p:$(basename "$f" .conf)=$(sed -n 's/^[[:space:]]*ssid=//p' "$f" | head -n1)"; done
        echo "listen=$(netstat -tlnp 2>/dev/null | awk '/3proxy/{print $4}' | tr '\n' ' ')"
        echo "up=$(ip link show wlan1 2>/dev/null | grep -qE '<[^>]*[,<]UP[,>]' && echo 1)"
        echo "timer=$(cat /tmp/wlan1-gui.timer.end 2>/dev/null)"; echo "now=$(date +%s)"
        echo "hidden=$(for f in /etc/wlan1/*.conf; do [ -f "$f" ] && grep -q 'scan_ssid=1' "$f" && printf '%s,' "$(basename "$f" .conf)"; done)"
        echo "signal=$(echo "$l" | sed -n 's/^[[:space:]]*signal: //p')"
        echo "ip=$(ip -4 -o addr show dev wlan1 2>/dev/null | awk '{print $4}' | head -n1)"
        kill -0 "$(cat /var/run/wlan1-wpa.pid 2>/dev/null)" 2>/dev/null && echo on=1
        kill -0 "$(cat /var/run/wlan1-3proxy.pid 2>/dev/null)" 2>/dev/null && echo proxy=1
        rm -f /tmp/wlan1-gui.inet
        for u in http://1.1.1.1 http://connectivitycheck.gstatic.com/generate_204; do
          curl -4 -s -o /dev/null -m 4 --interface wlan1 "$u" 2>/dev/null && touch /tmp/wlan1-gui.inet &
        done; wait
        if [ -f /tmp/wlan1-gui.inet ]; then
          echo inet=1
          e=$(curl -4 -sf -m 5 --interface wlan1 http://api.ipify.org || curl -4 -sf -m 5 --interface wlan1 http://ifconfig.me/ip)
          echo "extip=$e"
        fi
        """;
    // Имя сети задаёт чужая точка доступа: в командную строку идут только безопасные символы
    public static string Clean(string t) => Regex.Replace(t.Replace("\n", ", "), @"[^\p{L}\p{Nd} ._:/,+=@#\[\]-]", "");

    public static string Fill(Dictionary<string, string> values, string template, Func<string, string> clean) =>
        Regex.Replace(template, @"\{(\w+)\}", m => values.TryGetValue(m.Groups[1].Value, out var v) ? clean(v) : m.Value);

    // "адрес:порт ..." от 3proxy -> по строке на адрес роутера
    static string Proxies(string listen) => string.Join("\n", listen.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Select(a => (Ip: a[..a.LastIndexOf(':')], Port: a[(a.LastIndexOf(':') + 1)..]))
        .GroupBy(a => a.Ip).Select(g => $"{g.Key} → " + string.Join(", ", g.Select(a => a.Port).Distinct().OrderBy(x => x)
            .Select(x => x == "10800" ? "SOCKS 10800" : x == "10801" ? "HTTP 10801" : "сеть " + x))));

    public static async Task<Info> Status(Router router)
    {
        var v = (await router.Run(StatusScript)).Split('\n').Select(l => l.Split('=', 2)).Where(a => a.Length == 2)
            .ToDictionary(a => a[0], a => a[1].Trim());
        string Get(string k) => v.GetValueOrDefault(k, "");
        var saved = v.Where(p => p.Key.StartsWith("p:")).ToDictionary(p => p.Key[2..], p => p.Value);
        var ext = Regex.IsMatch(Get("extip"), @"^[0-9.]{7,15}$") ? Get("extip") : "не определён";
        var proxies = Proxies(Get("listen"));
        var values = new Dictionary<string, string> { ["ssid"] = Get("ssid"), ["signal"] = Get("signal"), ["ip"] = Get("ip"), ["extip"] = ext, ["router"] = router.Address, ["proxy"] = proxies, ["last_net"] = Get("net"), ["hidden"] = Get("hidden") };
        var state = Color.Gray; string text;
        if (Get("missing") == "1") { state = Color.Red; text = "На роутере не найден wlan1"; }
        else if (Get("on") != "1") text = $"{(Get("up") == "1" ? "wlan1 отключён от сети (интерфейс поднят)" : "wlan1 выключен")}\nРоутер: {router.Address}";
        else
        {
            state = Get("inet") == "1" && Get("proxy") == "1" ? Color.LimeGreen : Color.Gold;
            text = $"{(Get("ssid") == "" ? "не подключено к сети" : Get("ssid"))} {Get("signal")}\nИнтернет: {(Get("inet") == "1" ? "есть" : "нет")}, прокси: {(Get("proxy") == "1" ? "работает" : "нет")}\nВнешний IP: {ext}\nIP wlan1: {Get("ip")}\nРоутер: {router.Address}{(proxies == "" ? "" : "\nПрокси:\n" + proxies)}";
        }
        if (long.TryParse(Get("timer"), out var end) && long.TryParse(Get("now"), out var now) && end > now)
        {
            values["timer"] = Remaining(end - now);
            if (Get("on") == "1") text += "\nТаймер: осталось " + values["timer"];
        }
        values["signal_dbm"] = Regex.Match(Get("signal"), "-?\\d+").Value;
        var net = Get("on") == "1" && Get("ssid") != "" ? Get("net") : "";
        return new Info(state, text, values, saved, net);
    }

    // строки: номер|сигнал|SSID|канал|ширина|защита|hex
    // Took — сколько секунд скрипт сканировал на самом роутере (проход доводится до конца, поэтому обычно больше запрошенного)
    public static async Task<(List<string[]> Nets, int Took, int Passes)> Scan(Router router, int secs)
    {
        var text = await router.Run($"rm -f /tmp/wlan1-scan.list; s=$(date +%s); o=$(wlan1 scan {secs} </dev/null 2>&1); echo \"#took=$(( $(date +%s) - s ))\"; echo \"#passes=$(printf '%s\\n' \"$o\" | head -n 1 | tr -cd '.' | wc -c)\"; cat /tmp/wlan1-scan.list", secs + 80);
        var lines = text.Split('\n');
        int Tag(string t) => lines.Where(l => l.StartsWith(t)).Select(l => int.TryParse(l[t.Length..].Trim(), out var n) ? n : 0).FirstOrDefault();
        return (lines.Select(l => l.Split('|')).Where(a => a.Length == 7).ToList(), Tag("#took="), Tag("#passes="));
    }

    public static string SsidFromHex(string hex)
    {
        try { return Regex.IsMatch(hex, "^([0-9a-fA-F]{2})+$") ? Encoding.UTF8.GetString(Convert.FromHexString(hex)) : hex; } catch { return hex; }
    }

    // Архив сканов самого скрипта на роутере: hex|виден|сигнал|канал|ширина|подключались|виден(epoch)|подключались(epoch)
    public static async Task<List<SeenNet>> Archive(Router router)
    {
        var text = await router.Run("""d=$(grep -m1 '^SYNC_DIR=' /usr/lib/wlan1-lib.sh | cut -d= -f2- | sed 's/[[:space:]]*#.*//' | tr -d "\"'"); cat "$d/scan-archive.txt" 2>/dev/null""");
        var list = new List<SeenNet>();
        foreach (var l in text.Split('\n'))
        {
            var f = l.Trim().Split('|');
            if (f.Length < 7 || f[0] == "" || !long.TryParse(f[6], out var epoch) || epoch <= 0) continue;
            list.Add(new SeenNet { Hex = f[0].ToLowerInvariant(), Ssid = SsidFromHex(f[0]), Signal = int.TryParse(f[2], out var s) ? s : 0, Channel = f[3], Width = f[4], Sec = "?", Last = DateTimeOffset.FromUnixTimeSeconds(epoch).LocalDateTime });
        }
        return list;
    }

    public static async Task<string> SaveProfile(Router router, Dictionary<string, string> saved, string ssid, string hex, string pass)
    {
        if (pass != "" && (pass.Length < 8 || pass.Length > 64 || pass.Contains('\n') || pass.Contains('\r')))
            throw new Exception("Пароль WPA: 8–63 символа или 64 hex");
        var name = saved.FirstOrDefault(p => p.Value == hex).Key;
        if (name == null)
        {
            name = Regex.Replace(ssid, "[^A-Za-z0-9._-]", "_");
            if (!name.Any(char.IsLetterOrDigit) || saved.ContainsKey(name)) name = "net-" + hex[..Math.Min(12, hex.Length)];
        }
        var psk = pass == "" ? "    key_mgmt=NONE" : $"    psk={(pass.Length == 64 ? pass : $"\"{pass}\"")}\n    key_mgmt=WPA-PSK";
        await router.Run($"mkdir -p /etc/wlan1; umask 077; cat > /etc/wlan1/{name}.conf <<'WLAN1_END'\nnetwork={{\n    ssid={hex}\n{psk}\n}}\nWLAN1_END\n");
        return name;
    }

    // null — оверлей отключён или Overlay.exe нет рядом
    public static Process Overlay(Settings cfg, Dictionary<string, string> values, Color state, string title, string text, Dictionary<string, string> test = null)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "Overlay.exe");
        if (!File.Exists(exe)) return test == null ? null : throw new Exception("Overlay.exe не найден рядом с программой");
        if (test == null && !cfg.Overlay) return null;
        string Safe(string t) => t.Replace("<", "‹").Replace(">", "›").Replace("\n", "<br>");
        var p = new Dictionary<string, string>(test ?? cfg.OverlayParams);
        p["title"] = p.TryGetValue("title", out var tt) ? Fill(values, tt, Safe) : Safe(title);
        p["text"] = p.TryGetValue("text", out var tx) ? Fill(values, tx, Safe) : Safe(text);
        // высота по тексту: параметр height становится максимумом
        bool auto = p.GetValueOrDefault("auto-height", "да") != "нет";
        int I(string k, int d) => int.TryParse(p.GetValueOrDefault(k, ""), out var n) ? n : d;
        if (auto)
        {
            // значения по умолчанию Overlay.exe: отступ 16, шрифт 14 пт, заголовок 20 пт; 1 пт = 96/72 px
            const double px = 96.0 / 72;
            int w = I("width", 360), pad = I("padding", 16), fs = I("font-size", 14), ts = I("title-font-size", 20);
            int line = I("line-height", 0) > 0 ? I("line-height", 0) : (int)Math.Ceiling(fs * px * 1.35);
            int titleH = (int)Math.Ceiling(ts * px * 1.35) + 10;
            int cpl = Math.Max(8, (int)((w - 2 * pad) / (fs * px * 0.62)));
            int lines = p["text"].Split("<br>").Sum(l => Math.Max(1, (int)Math.Ceiling(l.Length / (double)cpl)));
            p["height"] = Math.Clamp(2 * pad + titleH + lines * line + line / 2, 80, I("height", 250)).ToString();
        }
        p.Remove("auto-height"); p.Remove("line-height");
        p.TryAdd("corner", "bottom-right");
        p.TryAdd("title-color", $"#{state.R:x2}{state.G:x2}{state.B:x2}");
        if (test != null) { p["timeout"] = "40"; p.Remove("no-click-close"); p.Remove("keep-open"); }
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        foreach (var (k, v) in p)
        {
            if (SettingsForm.Switches.Contains(k)) { if (v is "да" or "true" or "1") psi.ArgumentList.Add("--" + k); }
            else { psi.ArgumentList.Add("--" + k); psi.ArgumentList.Add(v); }
        }
        return Process.Start(psi);
    }
}

public record NetRow(string Profile, string Ssid, string Port, string Signal, DateTime? Last, bool Active, bool? Trusted, string Identity, string Name);
public record Op(bool Busy, string Text, bool Error, string Details);
public record HistRow(DateTime? Time, string Raw, string Net, string Signal, string Ip, string Event);

public interface IHost
{
    Task<List<NetRow>> LoadNets();
    Task ShowConnections(string ssid, string profile);
    Task ShowDiscovery(string ssid, string hex);
    Task Toggle(NetRow row);
    void OpenScan();
    void OpenSpeed();
    string LastScanInfo { get; }
    Task SetTrust(string profile, bool trusted);
    Task SetName(NetRow row);
    Task CheckSaved();
    Task<string> LoadNames();
    Task SaveNames(string text);
    string LoadWindow(string key);
    void SaveWindow(string key, string value);
    void PreviewBlink(string kind, int a, int b);
    event Action<Op> OpChanged;
    Op CurrentOp { get; }
    NetRow InfoFor(string hex);
    List<(string[] Net, DateTime Seen)> SeenNets(HashSet<string> visible);
    string TimerInfo { get; }
    Task ToggleTimer();
    Task Disconnect();
    Task PowerOff();
    Task Check();
}

static class NetData
{
    // Порты и журнал подключений ведёт сам скрипт на роутере; пути читаем из его настроек
    const string Script = """
        p=$(grep -m1 '^PORTS_FILE=' /usr/bin/wlan1 | cut -d= -f2- | sed 's/[[:space:]]*#.*//' | tr -d "\"'")
        l=$(grep -m1 '^LOG_FILE=' /usr/bin/wlan1 | cut -d= -f2- | sed 's/[[:space:]]*#.*//' | tr -d "\"'")
        echo '#ports'; cat "$p" 2>/dev/null
        echo '#log'; tail -n 3000 "$l" 2>/dev/null
        d=$(grep -m1 '^SYNC_DIR=' /usr/lib/wlan1-lib.sh | cut -d= -f2- | sed 's/[[:space:]]*#.*//' | tr -d "\"'")
        echo '#nets'
        for f in "$d"/*-trusted.txt "$d"/*-not_trusted.txt; do
          [ -f "$f" ] || continue
          b=$(basename "$f" .txt)
          case "$b" in *-not_trusted) n=${b%-not_trusted}; t=no;; *) n=${b%-trusted}; t=yes;; esac
          echo "$n|$t|$(head -n1 "$d/$n-name.txt" 2>/dev/null | tr -d '\r')|$(sed -n 's/^Личность в сети:[[:space:]]*//p' "$f" | head -n1)"
        done
        grep -qF -- '-name.txt' /usr/lib/wlan1-lib.sh 2>/dev/null && echo '#names_ok'
        """;

    public static async Task<(Dictionary<string, string> Ports, List<HistRow> Log, Dictionary<string, (bool Trusted, string Identity, string Name)> Meta, bool NamesOk)> Load(Router router)
    {
        var ports = new Dictionary<string, string>(); var log = new List<HistRow>(); var meta = new Dictionary<string, (bool, string, string)>(); var section = ""; bool namesOk = false;
        foreach (var raw in (await router.Run(Script)).Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line == "#names_ok") { namesOk = true; continue; }
            if (line is "#ports" or "#log" or "#nets") { section = line; continue; }
            if (section == "#ports")
            {
                int i = line.LastIndexOf(" - ");
                if (!line.TrimStart().StartsWith('#') && i > 0) ports[line[..i].Trim()] = line[(i + 3)..].Trim();
            }
            else if (section == "#nets")
            {
                var f = line.Split('|', 4);
                if (f.Length == 4) meta[f[0]] = (f[1] == "yes", f[3].Trim(), f[2].Trim());
            }
            else if (section == "#log")
            {
                var m = Regex.Match(line, @"^(\d{4}\.\d{2}\.\d{2} \d{2}-\d{2}-\d{2}) - (.*) - (-?\d+ dBm|-) - (\S+) - (connected|disconnected)");
                if (!m.Success) continue;
                DateTime? t = DateTime.TryParseExact(m.Groups[1].Value, "yyyy.dd.MM HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : null;
                log.Add(new HistRow(t, m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value));
            }
        }
        return (ports, log, meta, namesOk);
    }

    static string SsidOf(string value) =>
        Regex.IsMatch(value, "^([0-9a-fA-F]{2})+$") ? Encoding.UTF8.GetString(Convert.FromHexString(value)) : value.Trim('"');

    public static List<NetRow> Networks(Info s, Settings cfg, Dictionary<string, string> ports, List<HistRow> log, Dictionary<string, (bool Trusted, string Identity, string Name)> meta) =>
        s.Saved.Select(p =>
        {
            var ssid = SsidOf(p.Value);
            var times = log.Where(h => h.Event == "connected" && h.Time != null && (h.Net == ssid || h.Net == p.Key)).Select(h => h.Time).ToList();
            var hex = Convert.ToHexString(Encoding.UTF8.GetBytes(ssid));
            var scan = cfg.ScanCache.FirstOrDefault(n => n[6].Trim().Equals(hex, StringComparison.OrdinalIgnoreCase));
            var signal = p.Key == s.Net ? s.Values.GetValueOrDefault("signal_dbm", "") : scan?[1] ?? "";
            return new NetRow(p.Key, ssid, ports.GetValueOrDefault(ssid, ""), signal, times.Count > 0 ? times.Max() : null, p.Key == s.Net,
                meta.TryGetValue(p.Key, out var m) ? m.Trusted : null, meta.TryGetValue(p.Key, out var m2) ? m2.Identity : "", meta.TryGetValue(p.Key, out var m3) ? m3.Name : "");
        }).OrderByDescending(r => r.Active).ThenByDescending(r => r.Last ?? DateTime.MinValue).ThenBy(r => r.Ssid).ToList();
}
