using System.Runtime.InteropServices;
using MouseScan.Core.Input;

namespace MouseScan.App.Services;

/// <summary>
/// Alle übrigen Joysticks und Gamepads (USB/Bluetooth-HID, DirectInput) über die Windows-Joystick-Schnittstelle:
/// PlayStation Access-Controller, Taster-Interfaces im Joystick-Modus (z. B. Swifty), Mund-Joysticks, Pedale …
/// Bis zu 16 Geräte, je 32 Tasten, 6 Achsen und ein Steuerkreuz. Xbox-Controller kommen genauer über XInput.
/// Läuft nur, wenn ein Joystick zugeordnet ist oder der Monitor offen ist.
/// </summary>
internal sealed class JoystickDriver
{
    private const int MaxDevices = 16;
    private readonly Dictionary<int, Caps> _devices = new();
    private readonly Dictionary<string, double> _last = new();
    private DateTime _nextScan = DateTime.MinValue;

    private sealed record Caps(string Name, uint XMin, uint XMax, uint YMin, uint YMax, uint ZMin, uint ZMax,
        uint RMin, uint RMax, uint UMin, uint UMax, uint VMin, uint VMax, int Buttons, int Axes, bool Pov);

    public IReadOnlyCollection<string> DeviceNames => _devices.Values.Select(d => d.Name).ToList();

    /// <summary>Vom Haupttakt: Geräte abfragen und Änderungen melden.</summary>
    public void Poll(InputRouter router, TimeSpan now)
    {
        if (!router.Wants("joy:")) { _devices.Clear(); return; }
        if (DateTime.UtcNow >= _nextScan) Scan(router);

        foreach (var (id, caps) in _devices.ToList())
        {
            var info = new JOYINFOEX { dwSize = (uint)Marshal.SizeOf<JOYINFOEX>(), dwFlags = JOY_RETURNALL };
            if (joyGetPosEx((uint)id, ref info) != 0) { _devices.Remove(id); continue; }
            int n = id + 1;
            for (int b = 0; b < Math.Min(32, caps.Buttons); b++)
                Put(router, SignalIds.Joy(n, "b" + (b + 1)), (info.dwButtons & (1u << b)) != 0 ? 1 : 0, now);
            Put(router, SignalIds.Joy(n, "x"), Norm(info.dwXpos, caps.XMin, caps.XMax), now);
            Put(router, SignalIds.Joy(n, "y"), Norm(info.dwYpos, caps.YMin, caps.YMax), now);
            if (caps.Axes > 2) Put(router, SignalIds.Joy(n, "z"), Norm(info.dwZpos, caps.ZMin, caps.ZMax), now);
            if (caps.Axes > 3) Put(router, SignalIds.Joy(n, "r"), Norm(info.dwRpos, caps.RMin, caps.RMax), now);
            if (caps.Axes > 4) Put(router, SignalIds.Joy(n, "u"), Norm(info.dwUpos, caps.UMin, caps.UMax), now);
            if (caps.Axes > 5) Put(router, SignalIds.Joy(n, "v"), Norm(info.dwVpos, caps.VMin, caps.VMax), now);
            if (caps.Pov)
            {
                // Steuerkreuz: Winkel in Hundertstel Grad, 0xFFFF = Mitte. Schräg zählt für beide Richtungen.
                uint p = info.dwPOV;
                bool c = p > 36000;
                Put(router, SignalIds.Joy(n, "pov-up"), !c && (p >= 31500 || p <= 4500) ? 1 : 0, now);
                Put(router, SignalIds.Joy(n, "pov-right"), !c && p is >= 4500 and <= 13500 ? 1 : 0, now);
                Put(router, SignalIds.Joy(n, "pov-down"), !c && p is >= 13500 and <= 22500 ? 1 : 0, now);
                Put(router, SignalIds.Joy(n, "pov-left"), !c && p is >= 22500 and <= 31500 ? 1 : 0, now);
            }
        }
    }

    private void Scan(InputRouter router)
    {
        _nextScan = DateTime.UtcNow.AddSeconds(3);
        uint count = Math.Min(joyGetNumDevs(), MaxDevices);
        for (int id = 0; id < count; id++)
        {
            if (_devices.ContainsKey(id)) continue;
            var info = new JOYINFOEX { dwSize = (uint)Marshal.SizeOf<JOYINFOEX>(), dwFlags = JOY_RETURNALL };
            if (joyGetPosEx((uint)id, ref info) != 0) continue;
            if (joyGetDevCapsW((UIntPtr)id, out var c, (uint)Marshal.SizeOf<JOYCAPSW>()) != 0) continue;
            string name = string.IsNullOrWhiteSpace(c.szPname) ? $"Joystick {id + 1}" : c.szPname.Trim();
            var caps = new Caps(name, c.wXmin, c.wXmax, c.wYmin, c.wYmax, c.wZmin, c.wZmax, c.wRmin, c.wRmax,
                c.wUmin, c.wUmax, c.wVmin, c.wVmax, (int)c.wNumButtons, (int)c.wNumAxes, (c.wCaps & JOYCAPS_HASPOV) != 0);
            _devices[id] = caps;
            int n = id + 1;
            for (int b = 1; b <= Math.Min(32, caps.Buttons); b++)
                router.Describe(new SignalInfo(SignalIds.Joy(n, "b" + b), $"{name}: Taste {b}", SignalKind.Button));
            foreach (var a in new[] { "x", "y", "z", "r", "u", "v" }.Take(Math.Max(2, caps.Axes)))
                router.Describe(new SignalInfo(SignalIds.Joy(n, a), $"{name}: Achse {a.ToUpperInvariant()}", SignalKind.Axis));
            Log.Info($"Joystick erkannt: {name} (Nr. {n}, {caps.Buttons} Tasten, {caps.Axes} Achsen)");
        }
    }

    private void Put(InputRouter router, string id, double v, TimeSpan now)
    {
        if (_last.TryGetValue(id, out var old) && Math.Abs(old - v) < 0.004) return;
        _last[id] = v;
        router.Report(id, v, now);
    }

    private static double Norm(uint v, uint min, uint max) =>
        max <= min ? 0 : Math.Clamp((v - (double)min) / (max - min) * 2 - 1, -1, 1);

    // ------------------------------------------------------------------ winmm

    private const uint JOY_RETURNALL = 0xFF;
    private const uint JOYCAPS_HASPOV = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct JOYINFOEX
    {
        public uint dwSize, dwFlags, dwXpos, dwYpos, dwZpos, dwRpos, dwUpos, dwVpos, dwButtons, dwButtonNumber, dwPOV, dwReserved1, dwReserved2;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct JOYCAPSW
    {
        public ushort wMid, wPid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
        public uint wXmin, wXmax, wYmin, wYmax, wZmin, wZmax, wNumButtons, wPeriodMin, wPeriodMax;
        public uint wRmin, wRmax, wUmin, wUmax, wVmin, wVmax, wCaps, wMaxAxes, wNumAxes, wMaxButtons;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szRegKey;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szOEMVxD;
    }

    [DllImport("winmm.dll")] private static extern uint joyGetNumDevs();
    [DllImport("winmm.dll")] private static extern uint joyGetPosEx(uint uJoyID, ref JOYINFOEX pji);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern uint joyGetDevCapsW(UIntPtr uJoyID, out JOYCAPSW pjc, uint cbjc);
}
