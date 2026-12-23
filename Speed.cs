using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

record Srv(string Name, string Dl, string Ul, string Ping);

static class Speed
{
    const string Safe = @"^https?://[A-Za-z0-9._:/-]+$";
    static double Num(string s) => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
    static string Mbit(double v) => $"{v:F1} Мбит/с";

    static async Task<List<Srv>> List()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var json = await http.GetStringAsync("https://librespeed.org/backend-servers/servers.php");
        var list = new List<Srv>();
        foreach (var e in JsonDocument.Parse(json).RootElement.EnumerateArray())
        {
            string S(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
            var b = S("server"); if (b.StartsWith("//")) b = "https:" + b; if (!b.EndsWith('/')) b += "/";
            var s = new Srv(S("name"), b + S("dlURL"), b + S("ulURL"), b + S("pingURL"));
            if (new[] { s.Dl, s.Ul, s.Ping }.All(u => Regex.IsMatch(u, Safe))) list.Add(s);
        }
        return list.Count > 0 ? list : throw new Exception("пустой список серверов");
    }

    // Замер с компьютера идёт через SOCKS5-прокси роутера (тот же путь, что у вашего трафика), на роутере — curl через wlan1
    public static async Task Run(Router router, string proxyOverride, bool pc, bool rt, Action<string, string> report)
    {
        report("status", "Загрузка списка серверов…");
        var servers = await List();
        var proxy = proxyOverride != "" ? proxyOverride : new Uri("ssh://" + router.Address).Host + ":10800";
        HttpClient http = null; Srv srv = null;
        if (pc)
        {
            http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy("socks5://" + proxy), UseProxy = true, ConnectTimeout = TimeSpan.FromSeconds(5) }) { Timeout = TimeSpan.FromSeconds(30) };
            report("status", "Выбор ближайшего сервера (с компьютера через прокси)…");
            var sem = new SemaphoreSlim(24);
            var res = await Task.WhenAll(servers.Select(async s =>
            {
                await sem.WaitAsync();
                try
                {
                    var sw = Stopwatch.StartNew(); using var cts = new CancellationTokenSource(4000);
                    using var r = await http.GetAsync(s.Ping, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                    return (s, ms: r.IsSuccessStatusCode ? sw.ElapsedMilliseconds : long.MaxValue);
                }
                catch { return (s, ms: long.MaxValue); }
                finally { sem.Release(); }
            }));
            var best = res.OrderBy(r => r.ms).First();
            if (best.ms == long.MaxValue) { report("status", $"Прокси {proxy} недоступно с этого компьютера — замер только на роутере"); pc = false; }
            else srv = best.s;
        }
        if (!pc && !rt) throw new Exception("нечего измерять");
        if (srv == null)
        {
            report("status", "Выбор ближайшего сервера (на роутере)…");
            var urls = string.Join(' ', servers.Take(120).Select(s => s.Ping));
            var best = (await router.Run($$"""
                rm -f /tmp/lsping; i=0
                for u in {{urls}}; do
                  ( t=$(curl -4 -sf -o /dev/null -m 6 --interface wlan1 -w '%{time_total}' "$u") && echo "$t $u" >> /tmp/lsping ) &
                  i=$((i+1)); [ $((i%8)) -eq 0 ] && wait
                done; wait
                sort -n /tmp/lsping | head -n 1; rm -f /tmp/lsping
                """, 120)).Trim().Split(' ');
            srv = best.Length == 2 ? servers.FirstOrDefault(s => s.Ping == best[1]) : null;
            if (srv == null) throw new Exception("ни один сервер не ответил (на роутере curl должен поддерживать HTTPS)");
        }
        report("server", srv.Name);

        if (pc)
        {
            report("status", "Компьютер: пинг…");
            var pings = new List<long>();
            for (int i = 0; i < 5; i++) { var sw = Stopwatch.StartNew(); using var r = await http.GetAsync(srv.Ping); pings.Add(sw.ElapsedMilliseconds); }
            report("pc.ping", $"{pings.Skip(1).Min()} мс");

            report("status", "Компьютер: скачивание…");
            long bytes = 0; var sw1 = Stopwatch.StartNew(); using var c1 = new CancellationTokenSource(8000);
            await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
            {
                try
                {
                    using var r = await http.GetAsync(srv.Dl + "?ckSize=100", HttpCompletionOption.ResponseHeadersRead, c1.Token);
                    using var st = await r.Content.ReadAsStreamAsync(c1.Token);
                    var buf = new byte[65536]; int n;
                    while ((n = await st.ReadAsync(buf, c1.Token)) > 0) Interlocked.Add(ref bytes, n);
                }
                catch (OperationCanceledException) { }
            }));
            report("pc.down", Mbit(bytes * 8 / 1e6 / sw1.Elapsed.TotalSeconds));

            report("status", "Компьютер: отдача…");
            bytes = 0; var blob = RandomNumberGenerator.GetBytes(2 * 1024 * 1024); var sw2 = Stopwatch.StartNew(); using var c2 = new CancellationTokenSource(8000);
            await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
            {
                try
                {
                    while (!c2.IsCancellationRequested)
                    {
                        using var content = new ByteArrayContent(blob);
                        content.Headers.ContentType = new("application/octet-stream");
                        using var r = await http.PostAsync(srv.Ul, content, c2.Token);
                        Interlocked.Add(ref bytes, blob.Length);
                    }
                }
                catch (OperationCanceledException) { }
            }));
            report("pc.up", Mbit(bytes * 8 / 1e6 / sw2.Elapsed.TotalSeconds));
        }
        if (rt)
        {
            report("status", "Роутер: пинг…");
            var ping = Num(await router.Run($"curl -4 -s -o /dev/null --interface wlan1 -m 10 -w '%{{time_starttransfer}}\\n' {string.Join(' ', Enumerable.Repeat(srv.Ping, 5))} | tail -n 4 | sort -n | head -n 1")) * 1000;
            report("rt.ping", $"{ping:F0} мс");
            report("status", "Роутер: скачивание…");
            var down = Num(await router.Run($$"""
                for n in 1 2 3; do curl -4 -s -o /dev/null -m 8 --interface wlan1 -w '%{speed_download}\n' '{{srv.Dl}}?ckSize=100' > /tmp/lsd$n & done; wait
                cat /tmp/lsd? | awk '{s+=$1} END {printf "%.0f", s}'; rm -f /tmp/lsd?
                """, 40)) * 8 / 1e6;
            report("rt.down", Mbit(down));
            report("status", "Роутер: отдача…");
            var up = Num(await router.Run($$"""
                dd if=/dev/zero of=/tmp/ls.bin bs=1024 count=4096 2>/dev/null
                for n in 1 2 3; do curl -4 -s -o /dev/null -m 8 -H 'Content-Type: application/octet-stream' --interface wlan1 --data-binary @/tmp/ls.bin -w '%{speed_upload}\n' '{{srv.Ul}}' > /tmp/lsu$n & done; wait
                cat /tmp/lsu? | awk '{s+=$1} END {printf "%.0f", s}'; rm -f /tmp/lsu? /tmp/ls.bin
                """, 40)) * 8 / 1e6;
            report("rt.up", Mbit(up));
        }
        report("status", "Готово");
    }
}

class SpeedForm : Form
{
    public SpeedForm(Func<bool, bool, Action<string, string>, Task> run)
    {
        Text = "wlan1 — замер скорости (LibreSpeed)"; Width = 520; Height = 330; StartPosition = FormStartPosition.CenterScreen;
        var panel = new TableLayoutPanel { Dock = DockStyle.Top, Height = 170, ColumnCount = 3, Padding = new Padding(12) };
        var labels = new Dictionary<string, Label>();
        Label Cell(string t, bool bold = false) { var l = new Label { Text = t, AutoSize = true, Margin = new Padding(3, 6, 24, 6) }; if (bold) l.Font = new Font(Font, FontStyle.Bold); panel.Controls.Add(l); return l; }
        Cell(""); Cell("Компьютер (через прокси)", true); Cell("Роутер", true);
        foreach (var (k, t) in new[] { ("ping", "Пинг"), ("down", "Скачивание"), ("up", "Отдача") })
        { Cell(t, true); labels["pc." + k] = Cell("—"); labels["rt." + k] = Cell("—"); }
        var server = new Label { Dock = DockStyle.Top, Height = 28, Padding = new Padding(14, 6, 0, 0), Font = new Font(Font, FontStyle.Bold), Text = "Сервер: —" };
        var pcBox = new CheckBox { Text = "Компьютер", Checked = true, AutoSize = true };
        var rtBox = new CheckBox { Text = "Роутер", Checked = true, AutoSize = true };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(10, 4, 0, 0) };
        var start = new Button { Text = "Измерить", AutoSize = true };
        bar.Controls.AddRange(new Control[] { pcBox, rtBox, start });
        var status = new Label { Dock = DockStyle.Bottom, Height = 28, Padding = new Padding(14, 4, 0, 0) };
        Controls.Add(status); Controls.Add(panel); Controls.Add(server); Controls.Add(bar);
        async Task Go()
        {
            if (!pcBox.Checked && !rtBox.Checked) return;
            start.Enabled = false; server.Text = "Сервер: —";
            foreach (var l in labels.Values) l.Text = "—";
            try
            {
                await run(pcBox.Checked, rtBox.Checked, (k, v) => BeginInvoke(() =>
                {
                    if (IsDisposed) return;
                    if (k == "status") status.Text = v; else if (k == "server") server.Text = "Сервер: " + v; else labels[k].Text = v;
                }));
            }
            catch (Exception e) { if (!IsDisposed) status.Text = "Ошибка: " + e.Message; }
            if (!IsDisposed) start.Enabled = true;
        }
        start.Click += async (_, _) => await Go();
        Shown += async (_, _) => await Go();
    }
}
