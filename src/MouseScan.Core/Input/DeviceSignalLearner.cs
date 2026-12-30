using MouseScan.Core.Settings;

namespace MouseScan.Core.Input;

/// <summary>
/// Findet in den rohen Daten beliebiger Geräte das Bit, das der Taster umschaltet – ohne das Gerät zu kennen.
/// Erkannt wird ein vollständiger Druck: Bit geht an und wieder aus (gedrückt = 1, wie bei HID-Tasten üblich).
/// Liefert ein Gerät laufend Berichte und steht ein Bit dort lange auf 1, gilt auch „aus und wieder an“ (gedrückt = 0).
/// Bits, die ständig wechseln (Achsen, Sensoren, Zähler), werden übergangen.
/// </summary>
public sealed class DeviceSignalLearner
{
    /// <summary>Kürzer ist ein Wackler, länger ist kein Tasterdruck mehr.</summary>
    public static readonly TimeSpan MinPress = TimeSpan.FromMilliseconds(20), MaxPress = TimeSpan.FromSeconds(10);
    /// <summary>Mehr Wechsel als so viele innerhalb einer Sekunde: das Bit rauscht.</summary>
    public const int NoiseToggles = 4;
    /// <summary>So lange muss ein Bit bei laufenden Berichten auf 1 stehen, damit 1 als „Ruhe“ gilt.</summary>
    public static readonly TimeSpan RestHigh = TimeSpan.FromMilliseconds(500);

    private sealed class Stream
    {
        public byte[] Last = Array.Empty<byte>();
        public long Reports;
        /// <summary>Bekannter Ruhezustand (abgefragt) – dann ist die Richtung jedes Bits eindeutig.</summary>
        public byte[]? Rest;
        public readonly Dictionary<int, BitState> Bits = new();
    }

    private sealed class BitState
    {
        public TimeSpan Since;
        public long ReportAtChange;
        public TimeSpan? PressHigh, PressLow;
        public bool Noisy;
        public readonly Queue<TimeSpan> Toggles = new();
    }

    private readonly Dictionary<string, Stream> _streams = new();
    private TimeSpan _start;

    public void Reset(TimeSpan now)
    {
        _streams.Clear();
        _start = now;
    }

    /// <summary>
    /// Ruhezustand eines Geräts vorgeben. Nötig für I/O-Bausteine, die nur Änderungen melden und in Ruhe auf 1 stehen
    /// (Pull-up, Taster zieht auf 0) – aus den Änderungen allein wäre „gedrückt“ und „los“ nicht zu unterscheiden.
    /// </summary>
    public void Seed(string device, ReadOnlySpan<byte> report, bool numbered)
    {
        if (report.Length == 0 || report.Length > 512) return;
        _streams[$"{device}|{report.Length}|{(numbered ? report[0] : -1)}"] =
            new Stream { Last = report.ToArray(), Rest = report.ToArray(), Reports = 1 };
    }

    /// <summary>Einen Bericht verarbeiten. Gibt das gefundene Signal zurück, sobald ein vollständiger Druck erkannt ist.</summary>
    /// <param name="numbered">Das erste Byte ist eine Berichtsnummer (gehört nicht zu den Daten).</param>
    public DeviceSignal? Feed(string device, ReadOnlySpan<byte> report, bool numbered, TimeSpan now)
    {
        if (report.Length == 0 || report.Length > 512) return null;
        int id = numbered ? report[0] : -1;
        string key = $"{device}|{report.Length}|{id}";
        if (!_streams.TryGetValue(key, out var s))
        {
            s = new Stream { Last = report.ToArray(), Reports = 1 };
            _streams[key] = s;
            return null;
        }
        s.Reports++;
        DeviceSignal? found = null;
        for (int i = numbered ? 1 : 0; i < report.Length; i++)
        {
            int diff = s.Last[i] ^ report[i];
            if (diff == 0) continue;
            for (int b = 0; b < 8; b++)
            {
                int mask = 1 << b;
                if ((diff & mask) == 0) continue;
                var st = Bit(s, i * 8 + b);
                bool high = (report[i] & mask) != 0;
                found ??= Toggle(st, high, s.Rest == null ? null : (s.Rest[i] & mask) != 0, now, s.Reports) switch
                {
                    true => Make(device, report.Length, id, i, mask, activeLow: false),
                    false => Make(device, report.Length, id, i, mask, activeLow: true),
                    null => null,
                };
            }
        }
        s.Last = report.ToArray();
        return found;

        BitState Bit(Stream st, int n)
        {
            if (!st.Bits.TryGetValue(n, out var b))
                st.Bits[n] = b = new BitState { Since = _start, ReportAtChange = 0 };
            return b;
        }
    }

    /// <summary>Ein Bit hat gewechselt. <c>true</c> = Druck mit gedrückt = 1 erkannt, <c>false</c> = gedrückt = 0, <c>null</c> = noch nichts.</summary>
    private static bool? Toggle(BitState st, bool high, bool? restHigh, TimeSpan now, long reports)
    {
        st.Toggles.Enqueue(now);
        while (st.Toggles.Count > 0 && now - st.Toggles.Peek() > TimeSpan.FromSeconds(1)) st.Toggles.Dequeue();
        if (st.Toggles.Count > NoiseToggles) st.Noisy = true;

        bool? result = null;
        if (!st.Noisy)
        {
            if (restHigh is { } rest)
            {
                // Ruhe bekannt: weg davon = gedrückt, zurück = losgelassen.
                if (high != rest) st.PressHigh = now;
                else
                {
                    if (st.PressHigh is { } p && InRange(now - p)) result = !rest;
                    st.PressHigh = null;
                }
            }
            else if (high)
            {
                // Bei Ruhe = 0: Druck beginnt. Bei Ruhe = 1 (selten): Ende eines Drucks.
                if (st.PressLow is { } low && InRange(now - low)) result = false;
                st.PressLow = null;
                st.PressHigh = now;
            }
            else
            {
                if (st.PressHigh is { } hi && InRange(now - hi)) result = true;
                else
                {
                    // Stand das Bit bei laufenden Berichten lange auf 1, ist 1 offenbar die Ruhe – dies ist ein Druck.
                    bool longHigh = st.PressHigh == null && now - st.Since >= RestHigh && reports - st.ReportAtChange >= 3;
                    st.PressLow = longHigh ? now : null;
                }
                st.PressHigh = null;
            }
        }
        st.Since = now;
        st.ReportAtChange = reports;
        return result;
    }

    private static bool InRange(TimeSpan d) => d >= MinPress && d <= MaxPress;

    private static DeviceSignal Make(string device, int length, int id, int index, int mask, bool activeLow) => new()
    {
        Device = device, ReportLength = length, ReportId = id, ByteIndex = index, Mask = mask, ActiveLow = activeLow,
    };
}
