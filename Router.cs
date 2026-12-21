using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Renci.SshNet;

public class Settings
{
    public string User { get; set; } = "root";
    public string Password { get; set; } = "";
    public string Addresses { get; set; } = "192.168.1.1:22";
    public string HostKey { get; set; } = "";
    public int PollSeconds { get; set; } = 60;
    public int RecentDays { get; set; } = 14;
    public Dictionary<string, DateTime> Recent { get; set; } = new();
    public bool Overlay { get; set; } = true;
    public bool OverlayAlways { get; set; }
    public int OverlayTimeout { get; set; } = 6;
    public int OverlayOpacity { get; set; } = 85;
    public int OverlayWidth { get; set; } = 340;
    public int OverlayHeight { get; set; } = 170;
    public string OverlayBg { get; set; } = "#1e1e1e";
    public string OverlayArgs { get; set; } = "";

    static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "wlan1-gui", "settings.dat");
    // Весь файл зашифрован DPAPI: внутри пароли роутера и прокси
    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser)); }
        catch { return new Settings(); }
    }
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
        File.WriteAllBytes(FilePath, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(this), null, DataProtectionScope.CurrentUser));
    }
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
