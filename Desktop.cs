using System.Runtime.InteropServices;
using Microsoft.Win32;

static class Desktop
{
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool Autostart
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(Run); return k?.GetValue("wlan1-gui") != null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(Run);
            if (value) k.SetValue("wlan1-gui", $"\"{Environment.ProcessPath}\" --tray"); else k.DeleteValue("wlan1-gui", false);
        }
    }

    delegate bool EnumProc(IntPtr h, IntPtr p);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr p);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);

    // Поднимает окно процесса над панелью задач (работает при любом масштабе экрана)
    public static async Task KeepAboveTaskbar(int pid)
    {
        for (int i = 0; i < 30; i++)
        {
            await Task.Delay(100);
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out var owner);
                if (owner != pid || !IsWindowVisible(h) || !GetWindowRect(h, out var r)) return true;
                var area = Screen.FromHandle(h).WorkingArea;
                if (r.B > area.Bottom - 10)   // без смены размера, порядка и фокуса
                    SetWindowPos(h, IntPtr.Zero, r.L, area.Bottom - 10 - (r.B - r.T), 0, 0, 0x0001 | 0x0004 | 0x0010);
                return true;
            }, IntPtr.Zero);
        }
    }
}
