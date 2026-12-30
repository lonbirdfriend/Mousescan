using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MouseScan.App.Services;

/// <summary>
/// Liest die rohen Berichte beliebiger USB-/Bluetooth-HID-Geräte über Raw Input: Taster-Boxen im Joystick- oder
/// Herstellermodus, Joysticks, Fußschalter, Sondergeräte – alles, was Windows als HID-Gerät kennt, auch ohne Treiber.
/// Tastaturen, Mäuse und Touchscreens bleiben außen vor (die laufen über die Hooks bzw. gar nicht).
///
/// Läuft komplett auf dem Hook-Thread (unsichtbares Nachrichtenfenster). Angemeldet wird nur, was gebraucht wird:
/// beim Einlernen alle Geräte, sonst nur das eingestellte.
/// </summary>
internal sealed class RawHidInput
{
    public readonly record struct DeviceInfo(string Key, string Name, bool Numbered);

    private const uint WM_INPUT = 0x00FF, WM_INPUT_DEVICE_CHANGE = 0x00FE;
    private const uint RIM_TYPEHID = 2;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIDI_DEVICENAME = 0x20000007, RIDI_DEVICEINFO = 0x2000000b, RIDI_PREPARSEDDATA = 0x20000005;
    private const uint RIDEV_REMOVE = 0x1, RIDEV_INPUTSINK = 0x100, RIDEV_DEVNOTIFY = 0x2000;
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private readonly WndProc _proc;
    private readonly Dictionary<IntPtr, DeviceInfo> _devices = new();
    private readonly HashSet<(ushort Page, ushort Usage)> _registered = new();
    private IntPtr _hwnd;
    private byte[] _buffer = new byte[256];
    private Func<string, bool>? _filter;

    /// <summary>Ein Bericht (Hook-Thread). Der Puffer gilt nur während des Aufrufs.</summary>
    public event Action<DeviceInfo, ReadOnlyMemory<byte>>? Report;

    /// <summary>Liest die Geräte, die Raw Input nicht annimmt.</summary>
    public HidDirectReader Direct { get; } = new();

    public RawHidInput() => _proc = Proc;

    /// <summary>Nachrichtenfenster anlegen – auf dem Thread, dessen Nachrichtenschleife es bedient.</summary>
    public void Create()
    {
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = GetModuleHandle(null),
            lpszClassName = "MouseScan.RawHid",
        };
        RegisterClassEx(ref wc);
        _hwnd = CreateWindowEx(0, "MouseScan.RawHid", "", 0, 0, 0, 0, 0, HWND_MESSAGE, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) Log.Error($"Raw-Input-Fenster fehlgeschlagen ({Marshal.GetLastWin32Error()})");
    }

    /// <summary>
    /// Festlegen, welche Geräte gelesen werden: <paramref name="filter"/> bekommt die Gerätekennung,
    /// <c>null</c> = keine. Neu eingesteckte Geräte kommen beim nächsten Aufruf dazu.
    /// </summary>
    public void Update(Func<string, bool>? filter)
    {
        _filter = filter;
        if (_hwnd == IntPtr.Zero) return;
        var want = new HashSet<(ushort, ushort)>();
        var direct = new Dictionary<string, DeviceInfo>(StringComparer.OrdinalIgnoreCase);
        if (filter != null)
            foreach (var (handle, page, usage) in HidDevices())
            {
                if (Excluded(page, usage)) continue;
                var info = Info(handle);
                if (info == null || !filter(info.Value.Key)) continue;
                // „Nutzung 0“ nimmt Raw Input nicht an (Fehler 87) – z. B. IO-Warrior in DIPAX-Boxen.
                if (usage != 0) want.Add((page, usage));
                else if (PathOf(handle) is { } path) direct[path] = info.Value;
            }
        Direct.Update(direct);

        foreach (var pair in _registered.Where(p => !want.Contains(p)).ToList())
        {
            Register(pair, RIDEV_REMOVE, IntPtr.Zero);
            _registered.Remove(pair);
        }
        foreach (var pair in want.Where(p => !_registered.Contains(p)))
            if (Register(pair, RIDEV_INPUTSINK | RIDEV_DEVNOTIFY, _hwnd)) _registered.Add(pair);
            else Log.Info($"HID-Sammlung {pair.Item1:X4}/{pair.Item2:X4} lässt sich nicht lesen ({Marshal.GetLastWin32Error()})");
    }

    /// <summary>Tastatur, Maus und Zeiger kommen über die Hooks; Touchscreens und Stifte brauchen wir nicht.</summary>
    private static bool Excluded(ushort page, ushort usage) =>
        (page == 0x01 && usage is 0x01 or 0x02 or 0x06 or 0x07) || page == 0x0D;

    private static bool Register((ushort Page, ushort Usage) pair, uint flags, IntPtr hwnd)
    {
        var rid = new[] { new RAWINPUTDEVICE { usUsagePage = pair.Page, usUsage = pair.Usage, dwFlags = flags, hwndTarget = hwnd } };
        return RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
    }

    private static IEnumerable<(IntPtr Handle, ushort Page, ushort Usage)> HidDevices()
    {
        uint count = 0, size = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
        if (GetRawInputDeviceList(null, ref count, size) != 0 || count == 0) yield break;
        var list = new RAWINPUTDEVICELIST[count + 8];
        count = (uint)list.Length;
        uint got = GetRawInputDeviceList(list, ref count, size);
        if (got == uint.MaxValue) yield break;
        for (int i = 0; i < got; i++)
        {
            if (list[i].dwType != RIM_TYPEHID) continue;
            var buf = new byte[32];
            BitConverter.TryWriteBytes(buf.AsSpan(0, 4), 32u);
            uint bs = 32;
            if (GetRawInputDeviceInfo(list[i].hDevice, RIDI_DEVICEINFO, buf, ref bs) == uint.MaxValue) continue;
            yield return (list[i].hDevice, BitConverter.ToUInt16(buf, 20), BitConverter.ToUInt16(buf, 22));
        }
    }

    private IntPtr Proc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_INPUT)
        {
            try { OnInput(lParam); }
            catch (Exception ex) { Log.Error("Raw Input", ex); }
        }
        else if (msg == WM_INPUT_DEVICE_CHANGE)
        {
            _devices.Remove(lParam);
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void OnInput(IntPtr hRaw)
    {
        int header = 8 + 2 * IntPtr.Size;
        uint size = 0;
        GetRawInputData(hRaw, RID_INPUT, null, ref size, (uint)header);
        if (size == 0) return;
        if (_buffer.Length < size) _buffer = new byte[size];
        if (GetRawInputData(hRaw, RID_INPUT, _buffer, ref size, (uint)header) == uint.MaxValue) return;
        if (BitConverter.ToUInt32(_buffer, 0) != RIM_TYPEHID) return;
        IntPtr device = IntPtr.Size == 8 ? (IntPtr)BitConverter.ToInt64(_buffer, 8) : BitConverter.ToInt32(_buffer, 8);
        var info = Info(device);
        if (info == null || _filter?.Invoke(info.Value.Key) != true) return;
        int each = (int)BitConverter.ToUInt32(_buffer, header);
        int count = (int)BitConverter.ToUInt32(_buffer, header + 4);
        int at = header + 8;
        for (int i = 0; i < count && each > 0 && at + each <= size; i++, at += each)
            Report?.Invoke(info.Value, new ReadOnlyMemory<byte>(_buffer, at, each));
    }

    private static string? PathOf(IntPtr device)
    {
        uint chars = 0;
        GetRawInputDeviceInfo(device, RIDI_DEVICENAME, null, ref chars);
        if (chars == 0) return null;
        var buf = new byte[chars * 2 + 2];
        if (GetRawInputDeviceInfo(device, RIDI_DEVICENAME, buf, ref chars) == uint.MaxValue) return null;
        return System.Text.Encoding.Unicode.GetString(buf).TrimEnd('\0');
    }

    /// <summary>Kennung, Name und Berichtsnummerierung eines Geräts (zwischengespeichert).</summary>
    private DeviceInfo? Info(IntPtr device)
    {
        if (_devices.TryGetValue(device, out var known)) return known;
        if (PathOf(device) is not { } path) return null;
        string key = KeyOf(path);
        var info = new DeviceInfo(key, ProductName(path) ?? FallbackName(key), Numbered(device));
        _devices[device] = info;
        return info;
    }

    /// <summary>„\\?\HID#VID_1234&amp;PID_5678&amp;MI_01#7&amp;abc#{…}“ → „VID_1234&amp;PID_5678&amp;MI_01“ – ohne Anschluss-Teil.</summary>
    public static string KeyOf(string path)
    {
        var parts = path.Split('#');
        return (parts.Length >= 2 ? parts[1] : path).ToUpperInvariant();
    }

    private static string FallbackName(string key)
    {
        var m = System.Text.RegularExpressions.Regex.Match(key, @"VID[_&]0*([0-9A-F]{4}).*PID[_&]0*([0-9A-F]{4})");
        return m.Success ? $"USB-Gerät {m.Groups[1].Value}:{m.Groups[2].Value}" : "USB-Gerät";
    }

    private static string? ProductName(string path)
    {
        try
        {
            using var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) return null;
            var buf = new byte[256];
            if (!HidD_GetProductString(h, buf, (uint)buf.Length)) return null;
            string s = System.Text.Encoding.Unicode.GetString(buf);
            int z = s.IndexOf('\0');
            s = (z >= 0 ? s[..z] : s).Trim();
            return s.Length > 0 ? s : null;
        }
        catch { return null; }
    }

    /// <summary>Nummeriert das Gerät seine Berichte (erstes Byte = Berichtsnummer)?</summary>
    private static bool Numbered(IntPtr device)
    {
        uint size = 0;
        GetRawInputDeviceInfo(device, RIDI_PREPARSEDDATA, null, ref size);
        if (size == 0) return false;
        var pre = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputDeviceInfo(device, RIDI_PREPARSEDDATA, pre, ref size) == uint.MaxValue) return false;
            var caps = new byte[64];
            if (HidP_GetCaps(pre, caps) != HIDP_STATUS_SUCCESS) return false;
            ushort buttons = BitConverter.ToUInt16(caps, 46), values = BitConverter.ToUInt16(caps, 48);
            // HIDP_BUTTON_CAPS und HIDP_VALUE_CAPS sind je 72 Bytes groß, die Berichtsnummer steht an Stelle 2.
            const int Entry = 72;
            if (buttons > 0)
            {
                var b = new byte[buttons * Entry];
                ushort n = buttons;
                if (HidP_GetButtonCaps(0, b, ref n, pre) == HIDP_STATUS_SUCCESS)
                    for (int i = 0; i < n; i++) if (b[i * Entry + 2] != 0) return true;
            }
            if (values > 0)
            {
                var v = new byte[values * Entry];
                ushort n = values;
                if (HidP_GetValueCaps(0, v, ref n, pre) == HIDP_STATUS_SUCCESS)
                    for (int i = 0; i < n; i++) if (v[i * Entry + 2] != 0) return true;
            }
            return false;
        }
        finally { Marshal.FreeHGlobal(pre); }
    }

    // ------------------------------------------------------------------ Win32

    private const int HIDP_STATUS_SUCCESS = 0x00110000;
    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize, style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage, usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICELIST
    {
        public IntPtr hDevice;
        public uint dwType;
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint GetRawInputDeviceList([In, Out] RAWINPUTDEVICELIST[]? list, ref uint count, uint size);
    [DllImport("user32.dll", SetLastError = true, EntryPoint = "GetRawInputDeviceInfoW")] private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, byte[]? data, ref uint size);
    [DllImport("user32.dll", SetLastError = true, EntryPoint = "GetRawInputDeviceInfoW")] private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr raw, uint command, byte[]? data, ref uint size, uint header);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("hid.dll")] private static extern bool HidD_GetProductString(SafeFileHandle h, byte[] buffer, uint length);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr preparsed, byte[] caps);
    [DllImport("hid.dll")] private static extern int HidP_GetButtonCaps(int reportType, byte[] caps, ref ushort length, IntPtr preparsed);
    [DllImport("hid.dll")] private static extern int HidP_GetValueCaps(int reportType, byte[] caps, ref ushort length, IntPtr preparsed);
}
