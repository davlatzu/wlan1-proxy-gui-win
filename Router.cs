using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Renci.SshNet;

public partial class Settings
{
    public string User { get; set; } = "root";
    public string Password { get; set; } = "";
    public string Addresses { get; set; } = "192.168.1.1:22";
    public string HostKey { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public string LoadNote { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool NoSave { get; set; }
    public int PollSeconds { get; set; } = 60;
    public int RecentDays { get; set; } = 14;
    public Dictionary<string, DateTime> Recent { get; set; } = new();
    public bool Overlay { get; set; } = true;
    public bool OverlayAlways { get; set; }
    public bool Muted { get; set; }
    public int BlinkCycles { get; set; }
    public bool KeepNet { get; set; }
    public Dictionary<string, string> Windows { get; set; } = new();
    public int FailConfirm { get; set; } = 2;
    public double ScanPass { get; set; }
    public bool BlinkEnabled { get; set; } = true;
    public string IconsDir { get; set; } = "";
    public Dictionary<string, string> Blink { get; set; } = new();
    public static readonly (string Key, string Title)[] BlinkKinds =
    {
        ("up_from_off", "Включение или подключение из выключенного (серый → зелёный)"),
        ("switch", "Переключение на другую сеть (зелёный → серый)"),
        ("up_from_noinet", "Подключение из состояния «нет интернета» (жёлтый → зелёный)"),
        ("up_from_error", "Подключение при недоступном роутере (красный → зелёный)"),
        ("down", "Выключение или отключение от сети (текущий → серый)"),
    };
    public (int A, int B) BlinkMs(string key)
    {
        var p = Blink.GetValueOrDefault(key, "").Split(',');
        int N(int i) => p.Length > i && int.TryParse(p[i], out var n) ? Math.Clamp(n, 100, 5000) : (i == 0 ? 700 : 300);
        return (N(0), N(1));
    }
    public int ScanSeconds { get; set; } = 10;
    public int SeenDays { get; set; } = 30;
    [System.Text.Json.Serialization.JsonIgnore] public Dictionary<string, SeenNet> Seen { get; set; } = new();
    public string SpeedProxy { get; set; } = "";
    public bool ShowWindow { get; set; } = true;
    public List<string[]> ScanCache { get; set; } = new();
    public HashSet<string> History { get; set; } = new();
    public Dictionary<string, string> OverlayParams { get; set; } = new() { ["timeout"] = "6", ["width"] = "360", ["height"] = "250" };
    public Dictionary<string, string> Commands { get; set; } = new();
}

public sealed class Router : IDisposable
{
    readonly Settings cfg;
    SshClient ssh;
    public string Address { get; private set; }
    public bool KeyChanged { get; set; }
    public Router(Settings s) => cfg = s;

    // Строка адреса: host[:port] [socks5://[user:pass@]host:port]
    SshClient Open(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var target = new Uri("ssh://" + parts[0]);
        int port = target.Port > 0 ? target.Port : 22;
        var auth = new PasswordAuthenticationMethod(cfg.User, cfg.Password);
        ConnectionInfo info;
        if (parts.Length > 1)
        {
            var p = new Uri(parts[1]);
            var u = p.UserInfo.Split(':', 2);
            info = new ConnectionInfo(target.Host, port, cfg.User, ProxyTypes.Socks5, p.Host, p.Port,
                Uri.UnescapeDataString(u[0]), u.Length > 1 ? Uri.UnescapeDataString(u[1]) : "", auth);
        }
        else info = new ConnectionInfo(target.Host, port, cfg.User, auth);
        info.Timeout = TimeSpan.FromSeconds(8);
        var c = new SshClient(info);
        c.HostKeyReceived += (_, e) =>
        {
            e.CanTrust = true;   // ключ принимается всегда; о смене только уведомляем
            if (cfg.HostKey != e.FingerPrintSHA256)
            {
                if (cfg.HostKey != "") KeyChanged = true;
                cfg.HostKey = e.FingerPrintSHA256;
                cfg.Save();
            }
        };
        try { c.Connect(); return c; } catch { c.Dispose(); throw; }
    }

    // Проверка каждого адреса по отдельности
    public static async Task<string> Test(Settings s)
    {
        var lines = s.Addresses.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var results = await Task.WhenAll(lines.Select(l => Task.Run(() =>
        {
            var name = l.Split(' ')[0];
            try
            {
                var time = System.Diagnostics.Stopwatch.StartNew();
                using var c = new Router(s).Open(l);
                var found = c.RunCommand("command -v wlan1").Result.Trim() != "";
                return $"{name}: OK, {time.ElapsedMilliseconds} мс{(found ? "" : ", но wlan1 не найден")}";
            }
            catch (Exception e) { return $"{name}: ошибка — {e.Message}"; }
        })));
        return results.Length == 0 ? "Не задан ни один адрес" : string.Join("\n", results);
    }

    // Все адреса проверяются параллельно, берётся первый ответивший по порядку в списке
    async Task Connect()
    {
        if (ssh is { IsConnected: true }) return;
        ssh?.Dispose(); ssh = null;
        var lines = cfg.Addresses.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var tasks = lines.Select(l => Task.Run(() => Open(l))).ToArray();
        Exception last = new Exception("не задан ни один адрес");
        for (int i = 0; i < tasks.Length; i++)
        {
            try
            {
                var c = await tasks[i];
                if (ssh == null) { ssh = c; Address = lines[i].Split(' ')[0]; }
                foreach (var t in tasks.Skip(i + 1))
                    _ = t.ContinueWith(x => { if (x.IsCompletedSuccessfully) x.Result.Dispose(); else _ = x.Exception; });
                return;
            }
            catch (Exception e) { last = e; }
        }
        throw last;
    }

    public async Task<string> Run(string command, int seconds = 30)
    {
        await Connect();
        try
        {
            return await Task.Run(() =>
            {
                using var c = ssh.CreateCommand(command.Replace("\r", ""));
                c.CommandTimeout = TimeSpan.FromSeconds(seconds);
                return c.Execute();
            });
        }
        catch { ssh?.Dispose(); ssh = null; throw; }
    }
    public void Dispose() => ssh?.Dispose();
}

public class SeenNet { public string Hex, Ssid, Channel, Width, Sec; public int Signal; public DateTime Last; }
