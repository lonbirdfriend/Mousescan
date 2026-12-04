using System.Windows.Automation;
using MouseScan.Core.Elements;

namespace MouseScan.App.Services;

/// <summary>Was über das fokussierte Element bekannt ist.</summary>
internal sealed record FocusInfo(bool Editable, bool Password, RectD? Bounds, string Text, string Kind = "");

/// <summary>
/// Liest per UI Automation das fokussierte Element: ist es ein Eingabefeld, ein Passwortfeld,
/// wo liegt es und was steht darin (für die Mitschreibzeile der Tastatur).
/// </summary>
internal static class FocusProbe
{
    public static async Task<FocusInfo?> ReadAsync(int delayMs = 0, int timeoutMs = 1200)
    {
        if (delayMs > 0) await Task.Delay(delayMs);
        var t = Task.Run(Read);
        var done = await Task.WhenAny(t, Task.Delay(timeoutMs));
        return done == t ? t.Result : null;
    }

    /// <summary>
    /// Textdokument eines Editors (Word, WordPad, Editor, Rich-Text) – aber keine Browserseite,
    /// deren Seitenkörper ebenfalls als „Document“ mit TextPattern erscheint.
    /// </summary>
    public static bool IsEditorDocument(bool hasTextPattern, bool focusable, string? frameworkId, string? className = null) =>
        hasTextPattern && focusable && frameworkId is not ("Chrome" or "Gecko" or "WebView" or "MicrosoftEdge")
        && (className == null || EditorClasses.Any(e => className.StartsWith(e, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Bekannte Textbereiche von Editoren (Word, WordPad, Editor, Rich-Text, Scintilla-Editoren).
    /// Andere „Dokumente“ (PDF-Reader, Lesebereiche) öffnen die Tastatur nicht automatisch.</summary>
    private static readonly string[] EditorClasses = { "_WwG", "RICHEDIT", "RichEdit", "RichEditD2DPT", "Scintilla", "WindowsForms10.RichEdit" };

    /// <summary>Schreibgeschützt (Lesebereich, geschützte Ansicht)? Laut UIA-Textattribut des Dokuments.</summary>
    private static bool IsReadOnlyText(TextPattern tp)
    {
        try { return tp.DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is true; }
        catch { return false; }
    }

    private static FocusInfo? Read()
    {
        try
        {
            var el = AutomationElement.FocusedElement;
            if (el == null || el.Current.ProcessId == Environment.ProcessId) return null;
            var ct = el.Current.ControlType;
            bool password = el.Current.IsPassword;

            ValuePattern? vp = el.TryGetCurrentPattern(ValuePattern.Pattern, out var v) ? (ValuePattern)v : null;
            TextPattern? tp = el.TryGetCurrentPattern(TextPattern.Pattern, out var tpo) ? (TextPattern)tpo : null;

            bool editable =
                (ct == ControlType.Edit && (vp == null || !vp.Current.IsReadOnly)) ||
                ((ct == ControlType.ComboBox || ct == ControlType.Document) && vp != null && !vp.Current.IsReadOnly) ||
                (ct == ControlType.Document && vp == null && IsEditorDocument(tp != null, el.Current.IsKeyboardFocusable, el.Current.FrameworkId, el.Current.ClassName)
                    && !IsReadOnlyText(tp!));

            var r = el.Current.BoundingRectangle;
            RectD? bounds = r.IsEmpty || double.IsInfinity(r.Width) ? null : new RectD(r.X, r.Y, r.Width, r.Height);

            string text = "";
            if (!password && editable)
            {
                if (vp != null) text = vp.Current.Value ?? "";
                else if (tp != null) text = tp.DocumentRange.GetText(4000) ?? "";
                text = text.Replace("\r", "").Replace('\n', '↵');
                if (text.Length > 90) text = "…" + text[^90..];
            }
            return new FocusInfo(editable, password, bounds, password ? "••••••" : text, ct.ProgrammaticName.Replace("ControlType.", ""));
        }
        catch
        {
            return null;
        }
    }
}



