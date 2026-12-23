using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

public record Info(Color State, string Text, Dictionary<string, string> Values, Dictionary<string, string> Saved, string Net);

static class Core
{
    public const string CancelTimer = "kill $(cat /tmp/wlan1-gui.timer.pid 2>/dev/null) 2>/dev/null; rm -f /tmp/wlan1-gui.timer.pid /tmp/wlan1-gui.timer.end; ";
    public static string SetTimer(int sec) => CancelTimer + $"nohup sh -c 'sleep {sec}; wlan1 off </dev/null >/dev/null 2>&1; rm -f /tmp/wlan1-gui.timer.pid /tmp/wlan1-gui.timer.end' >/dev/null 2>&1 & echo $! > /tmp/wlan1-gui.timer.pid; echo $(( $(date +%s) + {sec} )) > /tmp/wlan1-gui.timer.end";
    public const string DisconnectKeepUp = "wlan1 off </dev/null >/dev/null 2>&1; ip link set wlan1 up";
    public const string CheckScript = """
        echo "== Адрес wlan1 =="; ip -4 -o addr show dev wlan1 | awk '{print $4}'
        echo; echo "== MAC wlan1 =="; cat /sys/class/net/wlan1/address
        echo; echo "== Маскировка имени и MAC (последняя запись ID в журнале) =="; wlan1 log 200 2>/dev/null </dev/null | grep -E '[[:space:]]ID[[:space:]]' | tail -n 1
        echo; echo "== Интернет: 1.1.1.1 =="; wlan1 test 1.1.1.1 2>&1 </dev/null | tail -n 5
        echo; echo "== Интернет: google.com =="; wlan1 test google.com 2>&1 </dev/null | tail -n 5
        """;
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
        echo "signal=$(echo "$l" | sed -n 's/^[[:space:]]*signal: //p')"
        echo "ip=$(ip -4 -o addr show dev wlan1 2>/dev/null | awk '{print $4}' | head -n1)"
        kill -0 "$(cat /var/run/wlan1-wpa.pid 2>/dev/null)" 2>/dev/null && echo on=1
        kill -0 "$(cat /var/run/wlan1-3proxy.pid 2>/dev/null)" 2>/dev/null && echo proxy=1
        if curl -4 -s -o /dev/null -m 5 --interface wlan1 http://1.1.1.1 2>/dev/null; then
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
        var values = new Dictionary<string, string> { ["ssid"] = Get("ssid"), ["signal"] = Get("signal"), ["ip"] = Get("ip"), ["extip"] = ext, ["router"] = router.Address, ["proxy"] = proxies };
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
    public static async Task<List<string[]>> Scan(Router router) =>
        (await router.Run("rm -f /tmp/wlan1-scan.list; wlan1 scan </dev/null >/dev/null 2>&1; cat /tmp/wlan1-scan.list", 90))
            .Split('\n').Select(l => l.Split('|')).Where(a => a.Length == 7).ToList();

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

public record NetRow(string Profile, string Ssid, string Port, string Signal, DateTime? Last, bool Active);
public record HistRow(DateTime? Time, string Raw, string Net, string Signal, string Ip, string Event);

public interface IHost
{
    Task<List<NetRow>> LoadNets();
    Task<List<HistRow>> LoadHistory();
    Task Toggle(NetRow row);
    void OpenScan();
    void OpenSpeed();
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
        """;

    public static async Task<(Dictionary<string, string> Ports, List<HistRow> Log)> Load(Router router)
    {
        var ports = new Dictionary<string, string>(); var log = new List<HistRow>(); var section = "";
        foreach (var raw in (await router.Run(Script)).Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line is "#ports" or "#log") { section = line; continue; }
            if (section == "#ports")
            {
                int i = line.LastIndexOf(" - ");
                if (!line.TrimStart().StartsWith('#') && i > 0) ports[line[..i].Trim()] = line[(i + 3)..].Trim();
            }
            else if (section == "#log")
            {
                var m = Regex.Match(line, @"^(\d{4}\.\d{2}\.\d{2} \d{2}-\d{2}-\d{2}) - (.*) - (-?\d+ dBm|-) - (\S+) - (connected|disconnected)");
                if (!m.Success) continue;
                DateTime? t = DateTime.TryParseExact(m.Groups[1].Value, "yyyy.dd.MM HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : null;
                log.Add(new HistRow(t, m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value));
            }
        }
        return (ports, log);
    }

    static string SsidOf(string value) =>
        Regex.IsMatch(value, "^([0-9a-fA-F]{2})+$") ? Encoding.UTF8.GetString(Convert.FromHexString(value)) : value.Trim('"');

    public static List<NetRow> Networks(Info s, Settings cfg, Dictionary<string, string> ports, List<HistRow> log) =>
        s.Saved.Select(p =>
        {
            var ssid = SsidOf(p.Value);
            var times = log.Where(h => h.Event == "connected" && h.Time != null && (h.Net == ssid || h.Net == p.Key)).Select(h => h.Time).ToList();
            var hex = Convert.ToHexString(Encoding.UTF8.GetBytes(ssid));
            var scan = cfg.ScanCache.FirstOrDefault(n => n[6].Trim().Equals(hex, StringComparison.OrdinalIgnoreCase));
            var signal = p.Key == s.Net ? s.Values.GetValueOrDefault("signal_dbm", "") : scan?[1] ?? "";
            return new NetRow(p.Key, ssid, ports.GetValueOrDefault(ssid, ""), signal, times.Count > 0 ? times.Max() : null, p.Key == s.Net);
        }).OrderByDescending(r => r.Active).ThenByDescending(r => r.Last ?? DateTime.MinValue).ThenBy(r => r.Ssid).ToList();
}
