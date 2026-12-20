using Avalonia.Media;
using MouseScan.Core.Settings;

namespace MouseScan.Mac.Views;

/// <summary>
/// Gestaltungs-Tokens. Leitlinien (aus dem Usability-Review):
/// ruhige, neutrale Flächen; Farbe nie als einziges Merkmal (Form + Nummer + Position);
/// Markierung = weiße Fläche, schwarze Schrift, schwarz-weißer Doppelrahmen – nie Gelb;
/// keine Leucht-/Schatteneffekte; Kontrast Text ≥ 7:1.
/// </summary>
internal sealed class Theme
{
    public required SolidColorBrush Background { get; init; }
    public required SolidColorBrush Surface { get; init; }
    public required SolidColorBrush SurfaceAlt { get; init; }
    public required SolidColorBrush Border { get; init; }
    public required SolidColorBrush Text { get; init; }
    public required SolidColorBrush TextDim { get; init; }
    // Markierung: im dunklen Design weiß mit schwarzem Rand, im hellen Design umgekehrt.
    public SolidColorBrush HiFill { get; init; } = Ui.Brush("#FFFFFFFF");
    public SolidColorBrush HiText { get; init; } = Ui.Brush("#FF000000");
    public SolidColorBrush HiOuter { get; init; } = Ui.Brush("#FFFFFFFF");
    public SolidColorBrush HiInner { get; init; } = Ui.Brush("#FF000000");
    public SolidColorBrush Back { get; } = Ui.Brush("#FFF59E0B");     // „Loslassen = zurück“
    public SolidColorBrush Abort { get; } = Ui.Brush("#FFEF4444");    // „Loslassen = abbrechen“
    public SolidColorBrush LampOn { get; } = Ui.Brush("#FF22C55E");
    public SolidColorBrush LampOff { get; init; } = Ui.Brush("#FF3F4652");
    public SolidColorBrush LampPaused { get; } = Ui.Brush("#FFF59E0B");
    /// <summary>Systemschrift (unter macOS San Francisco) – keine fest eingetragene Schrift.</summary>
    public FontFamily Font { get; } = FontFamily.Default;

    public static Theme Dark { get; } = new()
    {
        Background = Ui.Brush("#FF0E1116"),
        Surface = Ui.Brush("#FF1A1F27"),
        SurfaceAlt = Ui.Brush("#FF242B35"),
        Border = Ui.Brush("#FF323A46"),
        Text = Ui.Brush("#FFF5F7FA"),
        TextDim = Ui.Brush("#FFA9B2BF"),
    };

    public static Theme Light { get; } = new()
    {
        Background = Ui.Brush("#FFF1F4F8"),
        Surface = Ui.Brush("#FFFFFFFF"),
        SurfaceAlt = Ui.Brush("#FFE6EBF1"),
        Border = Ui.Brush("#FFC5CEDA"),
        Text = Ui.Brush("#FF0B1220"),
        TextDim = Ui.Brush("#FF3E4A5C"),
        LampOff = Ui.Brush("#FFB8C1CC"),
        HiFill = Ui.Brush("#FF0B1220"),
        HiText = Ui.Brush("#FFFFFFFF"),
        HiOuter = Ui.Brush("#FF0B1220"),
        HiInner = Ui.Brush("#FFFFFFFF"),
    };

    public static Theme For(AppSettings s) => s.General.Theme == ThemeKind.Light ? Light : Dark;

    /// <summary>Zeilenfarben. Klassisch wie die Papier-Wortampel; farbenblind-sicher nach Okabe-Ito.</summary>
    /// <param name="ampel">Wortampel: feste Ampelfarben. Sonst gelten die Farben des Layouts (farbenblind-sicher:
    /// die Okabe-Ito-Reihe).</param>
    public static string RowColor(AppSettings s, int row, string layoutColor, bool ampel = true)
    {
        if (!ampel)
            return s.Keyboard.Palette == ColorPalette.ColorBlindSafe
                ? new[] { "#56B4E9", "#009E73", "#F0E442", "#D55E00", "#CC79A7" }[row % 5]
                : layoutColor;
        if (s.Keyboard.Palette == ColorPalette.ColorBlindSafe)
            return row switch { 0 => "#009E73", 1 => "#F0E442", 2 => "#D55E00", 3 => "#0072B2", _ => layoutColor };
        // Klassisch, aber in Tönen mit besserer Unterscheidbarkeit
        return row switch { 0 => "#16A34A", 1 => "#EAB308", 2 => "#DC2626", 3 => "#16A34A", _ => layoutColor };
    }

    /// <summary>Form je Zeile – zweites Merkmal neben der Farbe.</summary>
    public static string RowShape(int row) => row switch { 0 => "●", 1 => "▲", 2 => "■", 3 => "◆", 4 => "★", _ => "●" };
}
