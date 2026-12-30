namespace MouseScan.Core.Settings;

/// <summary>
/// Ein Taster als einzelnes Bit in den Daten eines Geräts – damit funktioniert praktisch jede Taster-Box, auch ohne
/// eigenen Treiber: USB-/Bluetooth-HID-Geräte (Joystick-Modus, Herstellergeräte) liefern Berichte aus Bytes, ein
/// COM-Anschluss liefert seine Steuerleitungen (CTS, DSR, DCD) als ein Byte.
/// </summary>
public sealed class DeviceSignal
{
    /// <summary>Steuerleitungen eines COM-Anschlusses als Bits.</summary>
    public const int LineCts = 1, LineDsr = 2, LineDcd = 4;

    /// <summary>Gerät: bei HID die Kennung „VID_xxxx&amp;PID_yyyy…“ (ohne Anschluss-Teil, bleibt beim Umstecken gleich), bei COM z. B. „COM3“.</summary>
    public string Device { get; set; } = "";
    /// <summary>Anzeigename des Geräts.</summary>
    public string DeviceName { get; set; } = "";
    /// <summary>Länge des Berichts – Geräte mit mehreren Berichtsarten unterscheiden sich darin.</summary>
    public int ReportLength { get; set; }
    /// <summary>Berichtsnummer im ersten Byte, −1 = das Gerät nummeriert seine Berichte nicht.</summary>
    public int ReportId { get; set; } = -1;
    public int ByteIndex { get; set; }
    /// <summary>Genau ein Bit.</summary>
    public int Mask { get; set; }
    /// <summary>Gedrückt = Bit ist 0 (selten, manche Herstellergeräte).</summary>
    public bool ActiveLow { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsSet => Device.Length > 0 && Mask != 0;

    /// <summary>Ist der Taster laut diesem Bericht gedrückt? <c>null</c> = der Bericht betrifft ihn nicht.</summary>
    public bool? Read(string device, ReadOnlySpan<byte> report)
    {
        if (!IsSet || !string.Equals(device, Device, StringComparison.OrdinalIgnoreCase)) return null;
        if (report.Length != ReportLength || ByteIndex >= report.Length) return null;
        if (ReportId >= 0 && report[0] != ReportId) return null;
        bool bit = (report[ByteIndex] & Mask) != 0;
        return bit != ActiveLow;
    }

    public bool SameAs(DeviceSignal o) => string.Equals(Device, o.Device, StringComparison.OrdinalIgnoreCase)
        && ReportLength == o.ReportLength && ReportId == o.ReportId && ByteIndex == o.ByteIndex && Mask == o.Mask && ActiveLow == o.ActiveLow;

    public DeviceSignal Copy() => (DeviceSignal)MemberwiseClone();

    /// <summary>Kurzer Name für die Anzeige, z. B. „DIPAX MultiBox – Eingang 3“ oder „COM3 – Leitung CTS“.</summary>
    public string Describe()
    {
        string dev = DeviceName.Length > 0 ? DeviceName : Device;
        if (Device.StartsWith("COM", StringComparison.OrdinalIgnoreCase))
            return $"{dev} – Leitung {(Mask == LineCts ? "CTS" : Mask == LineDsr ? "DSR" : Mask == LineDcd ? "DCD" : $"0x{Mask:X}")}";
        int bit = System.Numerics.BitOperations.TrailingZeroCount(Mask);
        int dataByte = ReportId >= 0 ? ByteIndex - 1 : ByteIndex;
        return $"{dev} – Eingang {dataByte * 8 + bit + 1}";
    }
}
