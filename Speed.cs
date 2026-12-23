using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

public record SpeedResult(string Server, double Ping, double Down, double Up);

static class Speed
{
    const string Safe = @"^https?://[A-Za-z0-9._:/-]+$";
    static double Num(string s) => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

    // Замер идёт на роутере через wlan1 с публичным сервером LibreSpeed: скачивание, отдача, пинг
    public static async Task<SpeedResult> Run(Router router, Action<string, string> report)
    {
        report("status", "Загрузка списка серверов…");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var json = await http.GetStringAsync("https://librespeed.org/backend-servers/servers.php");
        var servers = new List<(string Name, string Dl, string Ul, string Ping)>();
        foreach (var e in JsonDocument.Parse(json).RootElement.EnumerateArray())
        {
            string S(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
            var b = S("server"); if (b.StartsWith("//")) b = "https:" + b; if (!b.EndsWith('/')) b += "/";
            var s = (S("name"), b + S("dlURL"), b + S("ulURL"), b + S("pingURL"));
            if (new[] { s.Item2, s.Item3, s.Item4 }.All(u => Regex.IsMatch(u, Safe))) servers.Add(s);
        }
        if (servers.Count == 0) throw new Exception("пустой список серверов");
        servers = servers.OrderBy(_ => Random.Shared.Next()).Take(60).ToList();

        report("status", "Выбор ближайшего сервера (с роутера)…");
        var best = (await router.Run($$"""
            rm -f /tmp/lsping; i=0
            for u in {{string.Join(' ', servers.Select(s => s.Ping))}}; do
              ( t=$(curl -4 -sf -o /dev/null -m 4 --interface wlan1 -w '%{time_total}' "$u") && echo "$t $u" >> /tmp/lsping ) &
              i=$((i+1)); [ $((i%12)) -eq 0 ] && wait
            done; wait
            sort -n /tmp/lsping | head -n 1; rm -f /tmp/lsping
            """, 90)).Trim().Split(' ');
        var srv = best.Length == 2 ? servers.FirstOrDefault(s => s.Ping == best[1]) : default;
        if (srv.Name == null) throw new Exception("ни один сервер не ответил (проверьте, что curl на роутере поддерживает HTTPS)");
        report("server", srv.Name);

        var ping = Num(await router.Run($"curl -4 -s -o /dev/null --interface wlan1 -m 10 -w '%{{time_starttransfer}}\\n' {string.Join(' ', Enumerable.Repeat(srv.Ping, 5))} | tail -n 4 | sort -n | head -n 1")) * 1000;
        report("ping", $"{ping:F0} мс");

        report("status", "Скачивание…");
        var down = Num(await router.Run($"curl -4 -s -o /dev/null -m 8 --interface wlan1 -w '%{{speed_download}}' '{srv.Dl}?ckSize=100'", 30)) * 8 / 1e6;
        report("down", $"{down:F1} Мбит/с");

        report("status", "Отдача…");
        var up = Num(await router.Run($$"""
            dd if=/dev/zero of=/tmp/ls.bin bs=1024 count=6144 2>/dev/null
            for n in 1 2 3; do curl -4 -s -o /dev/null -m 8 --interface wlan1 -H 'Content-Type: application/octet-stream' --data-binary @/tmp/ls.bin -w '%{size_upload} %{time_total}\n' '{{srv.Ul}}'; done | awk '{b+=$1; t+=$2} END {if (t>0) printf "%.0f", b/t}'
            rm -f /tmp/ls.bin
            """, 60)) * 8 / 1e6;
        report("up", $"{up:F1} Мбит/с");
        report("status", "Готово");
        return new SpeedResult(srv.Name, ping, down, up);
    }
}

class SpeedForm : Form
{
    public SpeedForm(Func<Action<string, string>, Task<SpeedResult>> run)
    {
        Text = "wlan1 — замер скорости (LibreSpeed)"; Width = 440; Height = 270; StartPosition = FormStartPosition.CenterScreen;
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(14) };
        var labels = new Dictionary<string, Label>();
        foreach (var (k, t) in new[] { ("server", "Сервер"), ("ping", "Пинг"), ("down", "Скачивание"), ("up", "Отдача") })
        {
            panel.Controls.Add(new Label { Text = t, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 6, 20, 6) });
            panel.Controls.Add(labels[k] = new Label { Text = "—", AutoSize = true, Margin = new Padding(3, 6, 3, 6) });
        }
        var status = new Label { Dock = DockStyle.Bottom, Height = 24, Padding = new Padding(14, 0, 0, 0) };
        var again = new Button { Text = "Повторить", Dock = DockStyle.Bottom, Height = 34 };
        Controls.Add(panel); Controls.Add(status); Controls.Add(again);
        async Task Go()
        {
            again.Enabled = false;
            foreach (var l in labels.Values) l.Text = "—";
            try
            {
                await run((k, v) => BeginInvoke(() => { if (!IsDisposed) (k == "status" ? status : labels[k]).Text = v; }));
            }
            catch (Exception e) { if (!IsDisposed) status.Text = "Ошибка: " + e.Message; }
            if (!IsDisposed) again.Enabled = true;
        }
        again.Click += async (_, _) => await Go();
        Shown += async (_, _) => await Go();
    }
}
