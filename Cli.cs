using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

static class Cli
{
    public const string Help = """
        wlan1 — управление из командной строки (wlan1.cmd лежит рядом с программой)

          wlan1 -h, --help             эта справка
          wlan1 --status [--json]      состояние
          wlan1 --on [профиль]         включить
          wlan1 --off                  выключить
          wlan1 --saved                сохранённые сети
          wlan1 --scan                 сканировать эфир
          wlan1 --connect SSID [пароль]  подключиться (без пароля — сохранённая или открытая сеть)
          wlan1 --test                 проверить подключение к роутеру
          wlan1 --overlay              показать статус в оверлее
          wlan1 --speed [--pc|--router]  замер скорости LibreSpeed (по умолчанию и там и там)
          wlan1 --check                проверка: адрес, маскировка имени/MAC, интернет (1.1.1.1, google.com)
          wlan1 --disconnect           отключиться от сети, не опуская интерфейс wlan1
          wlan1 --timer 30m            выключить wlan1 через 30 с/м/ч/д (s, m, h, d); --timer cancel — отменить
          wlan1-gui.exe --tray         запуск сразу в трей (для автозагрузки)

        Свои иконки трея: положите ok.png, noinet.png, off.png, error.png (PNG 256x256, с прозрачностью)
        в папку icons рядом с программой — подхватятся при следующем запуске. Нет файла — берётся встроенная.
        ok — всё работает, noinet — нет интернета или прокси, off — выключено, error — роутер недоступен.

        Код возврата: 0 — успех, интернет есть; 1 — нет интернета; 2 — wlan1 выключен; 3 — ошибка.
        Вывод в UTF-8.

        Примеры:
          wlan1 --status
          wlan1 --on Home
          wlan1 --connect "Cafe WiFi" "12345678"
          wlan1 --status --json > status.json

        Пример BAT:
          @echo off
          call wlan1 --status
          if errorlevel 1 call wlan1 --on
        """;

    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int n);

    public static int Run(string[] args)
    {
        var handle = GetStdHandle(-11);   // вывод перенаправлен в файл/программу — консоль не нужна
        if (handle == IntPtr.Zero || handle == new IntPtr(-1)) AttachConsole(-1);
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
        try { return Execute(args).GetAwaiter().GetResult(); }
        catch (Exception e) { Console.WriteLine("Ошибка: " + e.Message); return 3; }
        finally { Console.Out.Flush(); }
    }

    static async Task<int> Execute(string[] a)
    {
        var command = a[0].ToLowerInvariant();
        if (command is "-h" or "--help" or "/?") { Console.WriteLine(Help); return 0; }
        var cfg = Settings.Load();
        if (command == "--test") { var r = await Router.Test(cfg); Console.WriteLine(r); return r.Contains(": OK") ? 0 : 3; }
        using var router = new Router(cfg);

        async Task On(string name)
        {
            if (name != "" && !Regex.IsMatch(name, "^[A-Za-z0-9._-]+$")) throw new Exception("недопустимое имя профиля");
            Console.WriteLine((await router.Run($"wlan1 on {name} </dev/null >/tmp/wlan1-gui.out 2>&1; tail -n 6 /tmp/wlan1-gui.out", 180)).Trim());
        }
        async Task<int> Report(bool json = false, bool overlay = false)
        {
            var s = await Core.Status(router);
            Console.WriteLine(json ? JsonSerializer.Serialize(s.Values) : s.Text);
            if (overlay)
            {
                var p = Core.Overlay(cfg, s.Values, s.State, "wlan1", s.Text);
                if (p != null) await Desktop.KeepAboveTaskbar(p.Id);
            }
            return s.State == Color.LimeGreen ? 0 : s.State == Color.Gold ? 1 : s.State == Color.Gray ? 2 : 3;
        }
        async Task<int> Changed() { EventSignal(); return await Report(); }

        switch (command)
        {
            case "--status": return await Report(json: a.Contains("--json"));
            case "--speed":
                bool onlyPc = a.Contains("--pc"), onlyRt = a.Contains("--router");
                await Speed.Run(router, cfg.SpeedProxy.Trim(), !onlyRt, !onlyPc, (k, v) => Console.WriteLine(k == "status" ? v : $"{k}: {v}"));
                return 0;
            case "--check":
                foreach (var (title, cmd) in Core.CheckSteps) Console.WriteLine($"== {title} ==\n{Core.StripAnsi(await router.Run(cmd, 90)).Trim()}\n");
                return 0;
            case "--disconnect": await router.Run(Core.CancelTimer + Core.DisconnectKeepUp, 60); return await Changed();
            case "--timer" when a.Length > 1:
                if (a[1] == "cancel") { await router.Run(Core.CancelTimer); return await Changed(); }
                var tm = Regex.Match(a[1], "^(\\d+)([smhd])$");
                if (!tm.Success) throw new Exception("формат: --timer 30m (s, m, h, d) или --timer cancel");
                long secs = long.Parse(tm.Groups[1].Value) * "smhd".Select((ch, k) => (ch, k)).Where(x => x.ch == tm.Groups[2].Value[0]).Select(x => new[] { 1L, 60, 3600, 86400 }[x.k]).First();
                if (secs < 10 || secs > 365L * 86400) throw new Exception("от 10 секунд до 365 дней");
                await router.Run(Core.SetTimer((int)secs)); return await Changed();
            case "--overlay": return await Report(overlay: true);
            case "--on": await On(a.ElementAtOrDefault(1) ?? ""); return await Changed();
            case "--off":
                await router.Run(Core.CancelTimer + "wlan1 off </dev/null >/dev/null 2>&1", 60);
                EventSignal(); await Report(); return 0;
            case "--saved":
                foreach (var n in (await Core.Status(router)).Saved.Keys) Console.WriteLine(n);
                return 0;
            case "--scan":
                foreach (var n in (await Core.Scan(router, cfg.ScanSeconds)).Nets) Console.WriteLine($"{n[1],4} dBm  ch {n[3],3}  {n[5],-5} {Core.Clean(n[2])}");
                return 0;
            case "--connect" when a.Length > 1:
                var saved = (await Core.Status(router)).Saved;
                var hex = Convert.ToHexString(Encoding.UTF8.GetBytes(a[1])).ToLowerInvariant();
                var pass = a.ElementAtOrDefault(2) ?? "";
                var name = saved.ContainsKey(a[1]) ? a[1] : saved.FirstOrDefault(p => p.Value == hex).Key;
                if (name == null || pass != "") name = await Core.SaveProfile(router, saved, a[1], name != null ? saved[name] : hex, pass);
                await On(name); return await Changed();
            default: Console.WriteLine("Неизвестная команда\n\n" + Help); return 3;
        }
    }

    static void EventSignal()
    {
        if (EventWaitHandle.TryOpenExisting(Core.Signal, out var e)) { e.Set(); e.Dispose(); }
    }
}
