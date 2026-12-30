using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Настройки лежат в settings.ini рядом с программой: читаемый текст, пароли зашифрованы (DPAPI, только для вашей учётной записи Windows).
// Запись атомарная: временный файл, затем замена с копией settings.ini.bak — обрыв питания не оставляет пустой файл.
public partial class Settings
{
    static string Dir => AppContext.BaseDirectory;
    static string IniPath => Path.Combine(Dir, "settings.ini");
    static readonly object Lock = new();

    static string Protect(string plain) => plain == "" ? "" : "dpapi:" + Convert.ToHexString(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser));
    static string Unprotect(string v)
    {
        if (!v.StartsWith("dpapi:")) return v;   // можно вписать пароль открытым текстом — при сохранении он будет зашифрован
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromHexString(v[6..]), null, DataProtectionScope.CurrentUser)); }
        catch { return ""; }
    }
    static readonly Regex ProxyPass = new(@"(socks5://[^:@/\s]*:)([^@/\s]+)@");
    static string Esc(string k) => k.Replace("%", "%25").Replace("=", "%3D");
    static string Unesc(string k) => k.Replace("%3D", "=").Replace("%25", "%");
    static bool Flag(string v) => v.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "да";
    static int Int(string v, int def, int min, int max) => int.TryParse(v, out var n) ? Math.Clamp(n, min, max) : def;

    string ToIni()
    {
        var sb = new StringBuilder();
        sb.AppendLine("; wlan1-gui: настройки. Правьте при закрытой программе (выход через меню значка в трее).");
        sb.AppendLine("; Пароли хранятся зашифрованными (dpapi:...). Вместо этого можно вписать пароль открытым текстом — при следующем сохранении он зашифруется.");
        sb.AppendLine("; Строки address: хост:порт [socks5://логин:пароль@хост:порт], по приоритету.");
        sb.AppendLine("\n[connection]");
        sb.AppendLine($"user={User}\npassword={Protect(Password)}");
        foreach (var a in Addresses.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            sb.AppendLine("address=" + ProxyPass.Replace(a, m => m.Groups[2].Value.StartsWith("dpapi:") ? m.Value : m.Groups[1].Value + Protect(m.Groups[2].Value) + "@"));
        sb.AppendLine($"host_key={HostKey}\npoll_seconds={PollSeconds}\nrecent_days={RecentDays}\nshow_window={(ShowWindow ? 1 : 0)}\nspeed_proxy={SpeedProxy}\nscan_seconds={ScanSeconds}\nfail_confirm={FailConfirm}\nkeep_net={(KeepNet ? 1 : 0)}\nscan_pass_seconds={ScanPass.ToString(CultureInfo.InvariantCulture)}\nseen_days={SeenDays}");
        sb.AppendLine($"\n[overlay]\nenabled={(Overlay ? 1 : 0)}\nalways={(OverlayAlways ? 1 : 0)}\nmuted={(Muted ? 1 : 0)}");
        sb.AppendLine("\n[blink]   ; моргание значка при переключениях: ключ=мс «из», мс «в» (100–5000); cycles: число морганий, 0 = пока идёт операция; icons_dir пусто = папка icons рядом с программой");
        sb.AppendLine($"enabled={(BlinkEnabled ? 1 : 0)}\ncycles={BlinkCycles}\nicons_dir={IconsDir}");
        foreach (var (k, _) in BlinkKinds) { var (a, b) = BlinkMs(k); sb.AppendLine($"{k}={a},{b}"); }
        sb.AppendLine("\n[windows]   ; размер и положение окон: x,y,ширина,высота,развёрнуто");
        foreach (var (k, v) in Windows) sb.AppendLine($"{k}={v}");
        sb.AppendLine("\n[overlay_params]   ; параметры Overlay.exe, пусто = по умолчанию");
        foreach (var (k, v) in OverlayParams) sb.AppendLine($"{k}={v}");
        sb.AppendLine("\n[commands]   ; команды CMD по состояниям: ok, noinet, off, error");
        foreach (var (k, v) in Commands) if (v != "") sb.AppendLine($"{k}={v}");
        sb.AppendLine("\n[recent]   ; сеть=время последнего подключения");
        foreach (var (k, v) in Recent) sb.AppendLine($"{Esc(k)}={v:yyyy-MM-ddTHH:mm:ss}");
        sb.AppendLine("\n[history]   ; сети (hex SSID), к которым подключались");
        foreach (var h in History) sb.AppendLine("net=" + h);
        sb.AppendLine("\n[seen]   ; ранее обнаруженные сети: hex SSID|сигнал|канал|ширина|защита|когда видна (хранятся seen_days дней)");
        foreach (var n in Seen.Values) sb.AppendLine($"net={n.Hex}|{n.Signal}|{n.Channel}|{n.Width}|{n.Sec}|{n.Last:yyyy-MM-ddTHH:mm:ss}");
        sb.AppendLine("\n[scan_cache]   ; результаты последнего сканирования эфира");
        foreach (var n in ScanCache) sb.AppendLine("net=" + string.Join('|', n));
        return sb.ToString();
    }

    static Settings FromIni(string text)
    {
        var s = new Settings { OverlayParams = new(), Addresses = "" };
        var section = ""; var addresses = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line == "" || line[0] is ';' or '#') continue;
            if (line[0] == '[') { var e = line.IndexOf(']'); section = e > 0 ? line[1..e].Trim().ToLowerInvariant() : ""; continue; }
            var i = line.IndexOf('='); if (i <= 0) continue;
            string k = line[..i].Trim(), v = line[(i + 1)..].Trim();
            switch (section)
            {
                case "connection":
                    switch (k)
                    {
                        case "user": s.User = v; break;
                        case "password": s.Password = Unprotect(v); break;
                        case "address": addresses.Add(ProxyPass.Replace(v, m => m.Groups[2].Value.StartsWith("dpapi:") ? m.Groups[1].Value + Unprotect(m.Groups[2].Value) + "@" : m.Value)); break;
                        case "host_key": s.HostKey = v; break;
                        case "poll_seconds": s.PollSeconds = Int(v, 60, 5, 3600); break;
                        case "recent_days": s.RecentDays = Int(v, 14, 1, 365); break;
                        case "show_window": s.ShowWindow = Flag(v); break;
                        case "speed_proxy": s.SpeedProxy = v; break;
                        case "keep_net": s.KeepNet = Flag(v); break;
                        case "fail_confirm": s.FailConfirm = Int(v, 2, 1, 5); break;
                        case "scan_pass_seconds": s.ScanPass = double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var sp) ? Math.Clamp(sp, 0, 60) : 0; break;
                        case "scan_seconds": s.ScanSeconds = Int(v, 10, 3, 120); break;
                        case "seen_days": s.SeenDays = Int(v, 30, 1, 365); break;
                    }
                    break;
                case "overlay":
                    if (k == "enabled") s.Overlay = Flag(v); else if (k == "always") s.OverlayAlways = Flag(v); else if (k == "muted") s.Muted = Flag(v);
                    break;
                case "blink":
                    if (k == "enabled") s.BlinkEnabled = Flag(v); else if (k == "icons_dir") s.IconsDir = v; else if (k == "cycles") s.BlinkCycles = Int(v, 0, 0, 50); else s.Blink[k] = v;
                    break;
                case "windows": s.Windows[k] = v; break;
                case "overlay_params": if (v != "") s.OverlayParams[k] = v; break;
                case "commands": s.Commands[k] = v; break;
                case "recent": if (DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) s.Recent[Unesc(k)] = d; break;
                case "history": if (k == "net" && v != "") s.History.Add(v); break;
                case "seen":
                    var f = v.Split('|');
                    if (k == "net" && f.Length == 6 && DateTime.TryParse(f[5], CultureInfo.InvariantCulture, DateTimeStyles.None, out var seenAt))
                        s.Seen[f[0]] = new SeenNet { Hex = f[0], Ssid = Core.SsidFromHex(f[0]), Signal = int.TryParse(f[1], out var sg) ? sg : 0, Channel = f[2], Width = f[3], Sec = f[4], Last = seenAt };
                    break;
                case "scan_cache": if (k == "net" && v.Split('|').Length == 7) s.ScanCache.Add(v.Split('|')); break;
            }
        }
        s.Addresses = addresses.Count > 0 ? string.Join("\n", addresses) : "192.168.1.1:22";
        return s;
    }

    public static Settings Load()
    {
        string note = null;
        foreach (var path in new[] { IniPath, IniPath + ".bak" })
        {
            if (!File.Exists(path)) continue;
            try
            {
                var s = FromIni(File.ReadAllText(path, Encoding.UTF8));
                if (path != IniPath) s.LoadNote = "Основной файл settings.ini повреждён, восстановлено из settings.ini.bak";
                return s;
            }
            catch { note = "Не удалось прочитать settings.ini"; }
        }
        if (File.Exists(IniPath))   // повреждён и копии нет: сохраняем его для разбора, а не затираем
        {
            try { File.Move(IniPath, IniPath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")); } catch { }
            return new Settings { LoadNote = note + ": настройки сброшены, испорченный файл сохранён рядом (.corrupt-…)" };
        }
        // перенос из старого формата settings.dat (JSON, зашифрован целиком)
        foreach (var old in new[] { Path.Combine(Dir, "settings.dat"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "wlan1-gui", "settings.dat") })
        {
            if (!File.Exists(old)) continue;
            try
            {
                var s = JsonSerializer.Deserialize<Settings>(ProtectedData.Unprotect(File.ReadAllBytes(old), null, DataProtectionScope.CurrentUser));
                s.Save();
                try { File.Move(old, old + ".migrated", true); } catch { }
                s.LoadNote = "Настройки перенесены из settings.dat в settings.ini";
                return s;
            }
            catch { }
        }
        return new Settings();
    }

    public void Save()
    {
        if (NoSave) return;
        lock (Lock)
        {
            var tmp = IniPath + ".tmp";
            using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var bytes = new UTF8Encoding(false).GetBytes(ToIni());
                f.Write(bytes, 0, bytes.Length);
                f.Flush(true);   // на диск до замены
            }
            if (File.Exists(IniPath)) File.Replace(tmp, IniPath, IniPath + ".bak"); else File.Move(tmp, IniPath);
        }
    }
}
