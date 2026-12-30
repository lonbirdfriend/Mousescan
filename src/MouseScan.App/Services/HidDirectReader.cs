using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MouseScan.App.Services;

/// <summary>
/// Liest HID-Geräte direkt, die Raw Input nicht annimmt: I/O-Bausteine mit „Nutzung 0“ wie der IO-Warrior in den
/// DIPAX-Boxen (Windows lehnt deren Anmeldung mit Fehler 87 ab). Geöffnet wird geteilt – andere Software kann das
/// Gerät weiter benutzen. Solche Bausteine melden nur Änderungen; der Ruhezustand wird deshalb beim Öffnen abgefragt.
/// Jedes Gerät wird im Hintergrund gelesen, <see cref="Received"/> kommt von beliebigen Threads.
/// </summary>
internal sealed class HidDirectReader
{
    /// <param name="Data">Der Bericht; <c>null</c> = Gerät getrennt.</param>
    /// <param name="State">Abgefragter Zustand, keine Änderung.</param>
    public readonly record struct Item(RawHidInput.DeviceInfo Device, byte[]? Data, bool State);

    private readonly ConcurrentDictionary<string, CancellationTokenSource> _open = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _failed = new(StringComparer.OrdinalIgnoreCase);

    public event Action<Item>? Received;

    /// <summary>Genau diese Geräte lesen (Pfad → Gerät). Getrennte Geräte werden beim nächsten Aufruf neu geöffnet.</summary>
    public void Update(IReadOnlyDictionary<string, RawHidInput.DeviceInfo> want)
    {
        foreach (var path in _open.Keys.Where(p => !want.ContainsKey(p)).ToList())
            if (_open.TryRemove(path, out var old)) old.Cancel();
        foreach (var (path, info) in want)
        {
            if (_open.ContainsKey(path)) continue;
            var cts = new CancellationTokenSource();
            _open[path] = cts;
            _ = Task.Run(() => ReadAsync(path, info, cts));
        }
    }

    private async Task ReadAsync(string path, RawHidInput.DeviceInfo info, CancellationTokenSource cts)
    {
        bool opened = false;
        try
        {
            using var handle = CreateFile(path, GENERIC_READ, 3, IntPtr.Zero, 3, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                if (_failed.TryAdd(path, true)) Log.Info($"HID-Gerät {info.Key} ({info.Name}) lässt sich nicht öffnen ({error}) – belegt es eine andere Software?");
                return;
            }
            opened = true;
            _failed.TryRemove(path, out _);
            int length = ReportLength(handle);
            if (length <= 0) return;

            var state = new byte[length];
            if (HidD_GetInputReport(handle, state, (uint)length) && !cts.IsCancellationRequested)
                Received?.Invoke(new Item(info, state, true));

            using var stream = new FileStream(handle, FileAccess.Read, 0, isAsync: true);
            var buffer = new byte[length];
            while (!cts.IsCancellationRequested)
            {
                int n = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false);
                if (n <= 0) break;
                Received?.Invoke(new Item(info, buffer.AsSpan(0, n).ToArray(), false));
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { /* ausgesteckt */ }
        catch (Exception ex) { Log.Error($"HID-Gerät {info.Key}", ex); }
        finally
        {
            // Nur den eigenen Eintrag entfernen – inzwischen kann das Gerät neu geöffnet sein.
            _open.TryRemove(new KeyValuePair<string, CancellationTokenSource>(path, cts));
            // Ausgesteckt während des Drucks: Der Taster darf nicht gedrückt hängen bleiben.
            if (opened && !cts.IsCancellationRequested) Received?.Invoke(new Item(info, null, true));
        }
    }

    private static int ReportLength(SafeFileHandle handle)
    {
        if (!HidD_GetPreparsedData(handle, out var pre)) return 0;
        try
        {
            var caps = new byte[64];
            return HidP_GetCaps(pre, caps) == 0x00110000 ? BitConverter.ToUInt16(caps, 4) : 0;
        }
        finally { HidD_FreePreparsedData(pre); }
    }

    private const uint GENERIC_READ = 0x80000000, FILE_FLAG_OVERLAPPED = 0x40000000;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr preparsed);
    [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr preparsed);
    [DllImport("hid.dll")] private static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] buffer, uint length);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr preparsed, byte[] caps);
}
