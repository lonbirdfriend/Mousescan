using System.Globalization;
using System.Media;
using System.Speech.Synthesis;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;

namespace MouseScan.App.Services;

/// <summary>Akustische Rückmeldung (kurze Töne) und optionale Sprachausgabe („auditives Scannen“).</summary>
internal sealed class FeedbackService : IDisposable
{
    private readonly SoundPlayer _step = Make((1250, 22));
    private readonly SoundPlayer _select = Make((880, 40), (1320, 50));
    private readonly SoundPlayer _cancel = Make((520, 90), (390, 120));
    private readonly SoundPlayer _wake = Make((660, 70), (880, 70), (1100, 90));
    private readonly SoundPlayer _threshold = Make((440, 60), (0, 40), (440, 60));
    private SpeechSynthesizer? _speech;

    public AppSettings Settings { get; set; }

    public FeedbackService(AppSettings settings) => Settings = settings;

    public void Play(FeedbackKind kind)
    {
        if (!Settings.Feedback.Sounds) return;
        // Bei Sprachausgabe ersetzt die Stimme den Schritt-Ton.
        if (kind == FeedbackKind.Step && Settings.Feedback.Speech) return;
        try
        {
            (kind switch
            {
                FeedbackKind.Step => _step,
                FeedbackKind.Select => _select,
                FeedbackKind.Cancel => _cancel,
                FeedbackKind.Threshold => _threshold,
                _ => _wake,
            }).Play();
        }
        catch { /* kein Audiogerät */ }
    }

    public void Speak(string text)
    {
        if (!Settings.Feedback.Speech || string.IsNullOrWhiteSpace(text)) return;
        try
        {
            if (_speech == null)
            {
                _speech = new SpeechSynthesizer();
                _speech.SetOutputToDefaultAudioDevice();
                var de = _speech.GetInstalledVoices()
                    .FirstOrDefault(v => v.Enabled && v.VoiceInfo.Culture.TwoLetterISOLanguageName == "de");
                if (de != null) _speech.SelectVoice(de.VoiceInfo.Name);
                _speech.Rate = 1;
            }
            _speech.SpeakAsyncCancelAll();
            _speech.SpeakAsync(text);
        }
        catch (Exception ex)
        {
            Log.Error("Sprachausgabe", ex);
        }
    }

    private static SoundPlayer Make(params (double Freq, int Ms)[] parts)
    {
        const int rate = 22050;
        var samples = new List<short>();
        foreach (var (freq, ms) in parts)
        {
            int n = rate * ms / 1000;
            int fade = Math.Min(n / 4, rate * 5 / 1000);
            for (int i = 0; i < n; i++)
            {
                double env = Math.Min(1.0, Math.Min(i, n - 1 - i) / (double)Math.Max(1, fade));
                double amp = freq <= 0 ? 0 : 0.22;
                samples.Add((short)(Math.Sin(2 * Math.PI * freq * i / rate) * env * amp * short.MaxValue));
            }
        }
        var ms2 = new MemoryStream();
        using (var w = new BinaryWriter(ms2, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            int dataLen = samples.Count * 2;
            w.Write("RIFF"u8); w.Write(36 + dataLen); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(dataLen);
            foreach (var s in samples) w.Write(s);
        }
        ms2.Position = 0;
        var p = new SoundPlayer(ms2);
        p.Load();
        return p;
    }

    public void Dispose()
    {
        _speech?.Dispose();
        _step.Dispose(); _select.Dispose(); _cancel.Dispose(); _wake.Dispose(); _threshold.Dispose();
    }
}
