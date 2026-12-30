"""Ton für den Trailer – vollständig hier erzeugt (keine fremden Aufnahmen, keine Rechte Dritter).

Aufruf: python build/trailer-musik.py <taps.txt> <ton.wav> [--stimmen]
Braucht nur numpy. Mit --stimmen wird zusätzlich ausgegeben, wie laut jede Stimme für sich ist (zum Abmischen).

Der Ton wird nicht „dazu komponiert“, er entsteht aus der Bedienung: <taps.txt> schreibt `MouseScan.exe --trailer`
neben das Video – jede Bewegung des Tasters, jeder Schritt der Markierung, jede Linienposition mit Zeit.

  Schritt der Markierung   ein Holzton; je weiter die Markierung wandert, desto höher (a-Moll-Pentatonik)
  Taster gedrückt          ein weiches, tiefes „Klack“ – das ist die Trommel
  Taster losgelassen       ein kurzes, helles Klicken
  Auswahl / Buchstabe      der zuletzt gehörte Ton, länger ausklingend; ein ganzes Wort perlt als kleiner Lauf
  Morsen                   der Ton, den man vom Morsen kennt – so lang, wie der Taster wirklich gedrückt ist
  Linie                    ein leiser Gleitton, dessen Höhe der Linie folgt. Ziel ist der liegende Grundton:
                           zu weit gefahren klingt verstimmt, die Feineinstellung stimmt nach.
  unruhiger Druck          das Prellen des Kontakts als feines Rasseln – und trotzdem nur ein Klick

Darunter liegt nur ein Puls: Bass und Shaker im Raster der Bedienung. Bei Tempo „Schnell“ dauert ein Schritt 0,65 s
(der Schlag); gedrückt wird 0,2 s nach dem Schlag, losgelassen 0,4 s danach – das ergibt einen wiegenden Dreier,
und genau den spielt der Shaker. Solange die Linie läuft, schweigt der Puls bis auf einen leisen Herzschlag.
"""
import sys
import wave

import numpy as np

SR = 48000
TARGET_LUFS = -16.0
PEAK_LIMIT = 10 ** (-1.5 / 20)

# ---------------------------------------------------------------- Ereignisse lesen

args = [a for a in sys.argv[1:] if not a.startswith("--")]
taps = args[0] if len(args) > 0 else "taps.txt"
out = args[1] if len(args) > 1 else "ton.wav"
STEMS = "--stimmen" in sys.argv

events = []
with open(taps, encoding="utf-8") as fh:
    for line in fh:
        parts = line.split()
        if len(parts) >= 2:
            events.append((float(parts[0]), parts[1], parts[2:]))
events.sort(key=lambda e: e[0])


def ev(*kinds):
    return [(t, a) for t, k, a in events if k in kinds]


def first(kind, arg=None, default=None):
    for t, k, a in events:
        if k == kind and (arg is None or (a and a[0] == arg)):
            return t
    return default


BEAT = float(ev("tempo")[0][1][0]) if ev("tempo") else 0.65
TOTAL = float(ev("total")[0][1][0]) if ev("total") else events[-1][0] + 2.0
N = int(round(TOTAL * SR))
cuts = {a[0]: t for t, a in ev("cut")}
rng = np.random.RandomState(7)

dry = np.zeros((2, N))      # trocken (Bass, Klack)
room = np.zeros((2, N))     # bekommt etwas Raum (Holz, Glocke, Morseton)
stems = {}                  # nur mit --stimmen: jede Stimme einzeln

# ---------------------------------------------------------------- Bausteine


def hz(midi):
    return 440.0 * 2 ** ((midi - 69) / 12.0)


def edges(x, attack, release):
    """Weicher Anfang und weiches Ende – kein Knacken durch abgeschnittene Schwingungen."""
    a, r = int(attack * SR), int(release * SR)
    if a > 0:
        x[:a] *= 0.5 - 0.5 * np.cos(np.pi * np.arange(a) / a)
    if r > 0:
        x[-r:] *= 0.5 + 0.5 * np.cos(np.pi * np.arange(r) / r)
    return x


def place(who, bus, t, x, gain=1.0, pan=0.0):
    """Einen Klang der Stimme <who> zur Zeit t (Sekunden) auf den Bus legen; pan −1 links … +1 rechts."""
    i = int(round(t * SR))
    if i >= N or i < 0:
        return
    x = x[:N - i]
    angle = (pan + 1) * np.pi / 4
    left, right = gain * np.cos(angle) * np.sqrt(2), gain * np.sin(angle) * np.sqrt(2)
    bus[0, i:i + len(x)] += x * left
    bus[1, i:i + len(x)] += x * right
    if STEMS:
        stem = stems.setdefault(who, np.zeros((2, N), dtype=np.float32))
        stem[0, i:i + len(x)] += x * left
        stem[1, i:i + len(x)] += x * right


def band_noise(lo, hi, seconds=2.0):
    """Rauschen, auf ein Frequenzband begrenzt (weiche Kanten)."""
    n = int(seconds * SR)
    spec = np.fft.rfft(rng.randn(n))
    f = np.fft.rfftfreq(n, 1.0 / SR)
    mask = np.clip((f - lo * 0.8) / (lo * 0.2), 0, 1) * np.clip((hi * 1.2 - f) / (hi * 0.2), 0, 1)
    x = np.fft.irfft(spec * mask, n)
    return x / np.max(np.abs(x))


NOISE_CLICK = band_noise(1500, 5000)
NOISE_SNAP = band_noise(2500, 7500)
NOISE_SHAKE = band_noise(5500, 11500)


def noise(src, n):
    start = rng.randint(0, len(src) - n - 1)
    return src[start:start + n].copy()


def wood(f, ring=0.10):
    """Holzton (wie ein Marimba-Stab): Grundton, dazu kurz die 4. und 10. Teilschwingung."""
    n = int(SR * min(1.8, ring * 7 + 0.06))
    t = np.arange(n) / SR
    y = np.sin(2 * np.pi * f * t) * np.exp(-t / ring)
    y += 0.24 * np.sin(2 * np.pi * 4 * f * t) * np.exp(-t / (ring * 0.28))
    if 10 * f < 14000:
        y += 0.06 * np.sin(2 * np.pi * 10 * f * t) * np.exp(-t / (ring * 0.10))
    y += 0.07 * noise(NOISE_CLICK, n) * np.exp(-t / 0.003)      # der Schlägel trifft auf
    return edges(y, 0.002, 0.012)


def bell(f, ring=0.6):
    """Weicher Glockenton (wie ein Vibraphon): fast nur Grundton, langes Ausklingen."""
    n = int(SR * min(2.6, ring * 5 + 0.1))
    t = np.arange(n) / SR
    y = np.sin(2 * np.pi * f * t) * np.exp(-t / ring)
    y += 0.25 * np.sin(2 * np.pi * 2 * f * t) * np.exp(-t / (ring * 0.5))
    y += 0.10 * np.sin(2 * np.pi * 4 * f * t) * np.exp(-t / (ring * 0.2))
    return edges(y, 0.004, 0.03)


def klack():
    """Der Taster geht runter: ein weiches, dunkles „Tock“ – mehr Holz als Bassdrum, damit es nicht wummert."""
    n = int(SR * 0.30)
    t = np.arange(n) / SR
    f = 64 + 110 * np.exp(-t / 0.018)
    body = 0.60 * np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t / 0.060)
    knock = 0.60 * np.sin(2 * np.pi * 205 * t) * np.exp(-t / 0.018)
    snap = 0.22 * noise(NOISE_CLICK, n) * np.exp(-t / 0.0035)
    return edges(body + knock + snap, 0.0015, 0.03)


def klick(bright=1.0):
    """Der Taster kommt hoch: kurz und hell."""
    n = int(SR * 0.07)
    t = np.arange(n) / SR
    y = 0.7 * noise(NOISE_SNAP, n) * np.exp(-t / 0.0045)
    y += 0.35 * np.sin(2 * np.pi * 1050 * bright * t) * np.exp(-t / 0.009)
    return edges(y, 0.0008, 0.01)


def contact():
    """Ein einzelner Preller des Kontakts."""
    n = int(SR * 0.03)
    t = np.arange(n) / SR
    y = noise(NOISE_SNAP, n) * np.exp(-t / 0.0022)
    y += 0.4 * np.sin(2 * np.pi * rng.uniform(1700, 2600) * t) * np.exp(-t / 0.004)
    return edges(y, 0.0005, 0.006)


def tone(f, seconds):
    """Der Morseton."""
    n = max(int(SR * seconds), int(SR * 0.03))
    t = np.arange(n) / SR
    y = np.sin(2 * np.pi * f * t) + 0.10 * np.sin(2 * np.pi * 2 * f * t) + 0.04 * np.sin(2 * np.pi * 3 * f * t)
    return edges(y, 0.007, 0.012)


def bass(f, seconds, ring=0.32):
    n = int(SR * seconds)
    t = np.arange(n) / SR
    y = np.sin(2 * np.pi * f * t) + 0.38 * np.sin(2 * np.pi * 2 * f * t) + 0.10 * np.sin(2 * np.pi * 3 * f * t)
    y *= np.exp(-t / ring)
    return edges(y, 0.008, min(0.08, seconds / 3))


def shake(length=0.022):
    n = int(SR * (length * 6 + 0.01))
    t = np.arange(n) / SR
    return edges(noise(NOISE_SHAKE, n) * np.exp(-t / length), 0.004, 0.01)


# ---------------------------------------------------------------- Töne der Markierung

PENTA = [0, 3, 5, 7, 10]          # a c d e g


def penta(base, index):
    octave, degree = divmod(index, len(PENTA))
    return hz(base + 12 * octave + PENTA[degree])


def note_for(where, index):
    if where in ("menu", "rows", "choice"):
        return penta(57, index)            # ab a (220 Hz): die Auswahl beim Halten
    if where == "chars":
        return penta(69, index + 3)        # e'' g'' a'' c''': die Buchstaben einer Taste
    return penta(69, index)                # ab a' (440 Hz): Tasten und Wörter


CHIPS = [hz(69), hz(72), hz(76)]           # einfach · präzise · robust = a' c'' e''

presses = [t for t, _ in ev("down", "mdown")]
selects = [t for t, _ in ev("select")]
types = ev("type")
current = hz(69)
for t, kind, a in events:
    if kind == "step":
        index, count, where = int(a[0]), int(a[1]), a[2]
        current = note_for(where, index)
        # Der erste Schritt fällt mit dem Druck oder der Auswahl zusammen – die klingen schon selbst.
        if any(0 <= t - p < 0.08 for p in presses) or any(0 <= t - s < 0.08 for s in selects):
            continue
        pan = 0.0 if where == "rows" else (index / max(1, count - 1) - 0.5) * 0.9
        place("holz", room, t, wood(current), 0.34, pan)
    elif kind == "select":
        where = a[0]
        if where == "choice" or any(abs(t - tt) < 0.005 for tt, _ in types):
            continue                       # dort klingt der Klick bzw. das Geschriebene
        place("holz", room, t, wood(current, 0.20), 0.24)
        place("holz", room, t, wood(current * 2, 0.26), 0.14)
    elif kind == "type":
        text = a[0] if a else ""
        if len(text) <= 1:
            # ein Buchstabe: der gewählte Ton, als Glocke
            f = current if current > 500 else hz(81)
            place("glocke", room, t, bell(f, 0.55), 0.14, -0.1)
            place("glocke", room, t, bell(f * 1.5, 0.35), 0.045, 0.1)
        else:
            # ein ganzes Wort mit einem Druck: ein kleiner Lauf nach oben
            for i, m in enumerate([69, 72, 76, 81]):
                place("glocke", room, t + i * 0.062, bell(hz(m), 0.5), 0.095 + 0.008 * i, -0.3 + 0.2 * i)
    elif kind == "chip":
        place("holz", room, t, wood(CHIPS[int(a[0]) % 3], 0.11), 0.34, (int(a[0]) - 1) * 0.35)
    elif kind == "label":
        place("holz", room, t, wood(CHIPS[int(a[0]) % 3], 0.12), 0.30)

# ---------------------------------------------------------------- Der Taster

for t, _ in ev("down"):
    place("klack", dry, t, klack(), 0.40)
for t, _ in ev("up"):
    place("klick", dry, t, klick(), 0.20)

# Morsen: der Ton dauert genau so lange wie der Druck.
MORSE = hz(76)                               # e''
downs, ups = [t for t, _ in ev("mdown")], [t for t, _ in ev("mup")]
for d in downs:
    u = min([x for x in ups if x > d] or [d + 0.1])
    place("morse", room, d, tone(MORSE, u - d), 0.13)
    place("klick", dry, d, klick(0.8), 0.06)

# Prellen: jede Bewegung des Kontakts ist zu hören – fein, aber deutlich mehr als ein Druck.
for t, _ in ev("cdown", "cup"):
    place("prellen", dry, t, contact(), 0.20, rng.uniform(-0.3, 0.3))

# ---------------------------------------------------------------- Die Linie


def glide(kind, target_f, octaves, gain):
    """Gleitton: Höhe folgt der Linie; an der Stelle, an der sie stehen bleibt, trifft er target_f."""
    pts = [(t, float(a[0])) for t, a in ev(kind)]
    if len(pts) < 5:
        return None
    t0, t1, rest = pts[0][0], pts[-1][0], pts[-1][1]
    n = int((t1 - t0) * SR)
    t = t0 + np.arange(n) / SR
    pos = np.interp(t, [p[0] for p in pts], [p[1] for p in pts])
    f = target_f * 2 ** (octaves * (pos - rest))
    phase = 2 * np.pi * np.cumsum(f) / SR
    y = np.sin(phase) + 0.14 * np.sin(2 * phase) + 0.05 * np.sin(3 * phase)
    place("linie", room, t0, edges(y, 0.12, 0.05), gain)
    return t0, t1


x_line = glide("lx", hz(69), 2.0, 0.068)       # von links (tief) nach rechts, Ziel a'
y_line = glide("ly", hz(64), -1.5, 0.060)      # von oben (hoch) nach unten, Ziel e'

if x_line:
    # Der liegende Grundton, an dem man die Linie „stimmt“.
    start = x_line[0]
    end = first("mark", "aimed", x_line[1]) + 0.9
    n = int((end - start) * SR)
    t = np.arange(n) / SR
    drone = 0.050 * np.sin(2 * np.pi * 110 * t) + 0.036 * np.sin(2 * np.pi * 220 * t) + 0.036 * np.sin(2 * np.pi * 220.5 * t)
    drone += 0.030 * np.sin(2 * np.pi * hz(64) * t) + 0.022 * np.sin(2 * np.pi * 440 * t)
    place("grundton", room, start, edges(drone, 0.9, 1.0), 0.6)
    # Losgelassen: die erste Linie steht – der Ton rastet ein.
    locked = first("mark", "second")
    if locked is not None:
        place("holz", room, locked, wood(hz(69), 0.30), 0.26)
        place("glocke", room, locked, bell(hz(69), 0.6), 0.10)
    aimed = first("mark", "aimed")
    if aimed is not None:
        for m, g in ((57, 0.09), (64, 0.085), (69, 0.085), (76, 0.05)):
            place("glocke", room, aimed, bell(hz(m), 1.0), g, (m - 66) * 0.03)

# ---------------------------------------------------------------- Klick, gesendet, Antwort

for t, _ in ev("click"):
    place("klick", dry, t, klick(1.2), 0.20)
    place("klick", dry, t + 0.045, klick(1.0), 0.12)
for t, _ in ev("sent"):
    place("bass", dry, t, bass(110, 1.1, 0.5), 0.17)
    for i, m in enumerate([76, 81, 88]):
        place("glocke", room, t + 0.02 + i * 0.07, bell(hz(m), 0.7), 0.11, -0.2 + 0.2 * i)
for t, _ in ev("reply"):
    place("glocke", room, t + 0.20, bell(hz(84), 0.45), 0.10, -0.35)
    place("glocke", room, t + 0.40, bell(hz(81), 0.6), 0.11, -0.35)

# ---------------------------------------------------------------- Der Puls: Bass und Shaker

A, F, C, G = hz(45), hz(41), hz(48), hz(43)
final = first("final", default=TOTAL - 2 * BEAT)
bed = [                                      # (von, bis, Grundtöne je Takt)
    ("demo", "write", [A, F]),
    ("write", "qwertz", [A, F, C]),
    ("qwertz", "morse", [A, F, C, G]),
    ("morse", "precise", [F, G]),
    ("scope", "end", [F, G]),
    ("end", None, [A, F]),
]


def beats(start, end):
    k = 0
    while start + k * BEAT < end - 1e-6:
        yield k, start + k * BEAT
        k += 1


def shaker(start, end, level):
    for _, t in beats(start, end):
        for offset, g, length in ((0.0, 0.45, 0.018), (0.2, 0.30, 0.016), (0.4, 1.0, 0.030)):
            if t + offset < end:
                place("shaker", dry, t + offset, shake(length), level * g * rng.uniform(0.85, 1.15), 0.3)


for a, b, roots in bed:
    if a not in cuts:
        continue
    start, end = cuts[a], (cuts[b] if b else final)
    for k, t in beats(start, end):
        root = roots[(k // 4) % len(roots)]
        pos = k % 4
        if pos == 0:
            place("bass", dry, t, bass(root, 1.3 * BEAT), 0.16)
        elif pos == 2:
            place("bass", dry, t, bass(root, 0.9 * BEAT), 0.13)
        elif t + 0.4 < end:                  # Auftakt: 0,4 s nach dem Schlag – dort, wo sonst losgelassen wird
            place("bass", dry, t + 0.4, bass(root, 0.22, 0.25), 0.09)
    shaker(start, end, 0.19)

# Vorspann: Mit den drei Wörtern setzt leise der Shaker ein.
chips = ev("chip")
if chips and "demo" in cuts:
    shaker(chips[0][0], cuts["demo"], 0.11)

# Während die Linie läuft: nur ein leiser Herzschlag auf dem Schlag.
if "precise" in cuts and "scope" in cuts:
    for _, t in beats(cuts["precise"], cuts["scope"]):
        if not any(abs(t - s) < 0.01 for s, _ in ev("sent")):
            place("herzschlag", dry, t, bass(A, 0.30, 0.12), 0.12)

# Schluss: ein Akkord in C-Dur klingt aus.
place("bass", dry, final, bass(C, 2.0 * BEAT, 0.9), 0.17)
for m, g, pan in ((60, 0.10, -0.3), (67, 0.09, 0.0), (76, 0.08, 0.3), (72, 0.05, 0.15)):
    place("glocke", room, final, bell(hz(m), 1.3), g, pan)

# ---------------------------------------------------------------- Raum, Pegel, Ausgabe


def room_ir(seed, seconds=0.9, ring=0.16):
    r = np.random.RandomState(seed)
    n = int(seconds * SR)
    t = np.arange(n) / SR
    spec = np.fft.rfft(r.randn(n) * np.exp(-t / ring))
    f = np.fft.rfftfreq(n, 1.0 / SR)
    ir = np.fft.irfft(spec * np.clip((f - 250) / 150, 0, 1) * np.clip((7500 - f) / 2500, 0, 1), n)
    ir[:int(0.014 * SR)] = 0                 # kleine Vorverzögerung
    return ir / np.sqrt(np.sum(ir ** 2))


def convolve(x, ir):
    n = len(x) + len(ir) - 1
    size = 1 << (n - 1).bit_length()
    return np.fft.irfft(np.fft.rfft(x, size) * np.fft.rfft(ir, size), size)[:len(x)]


def k_weighted(x):
    """K-Bewertung nach ITU-R BS.1770 (im Frequenzbereich gerechnet)."""
    w = np.exp(-2j * np.pi * np.fft.rfftfreq(x.shape[1], 1.0))
    shelf = (1.53512485958697 - 2.69169618940638 * w + 1.19839281085285 * w ** 2) / (1 - 1.69065929318241 * w + 0.73248077421585 * w ** 2)
    high = (1 - 2 * w + w ** 2) / (1 - 1.99004745483398 * w + 0.99007225036621 * w ** 2)
    return np.fft.irfft(np.fft.rfft(x, axis=1) * shelf * high, x.shape[1], axis=1)


def block_levels(x):
    """Lautheit je 0,4-s-Block (alle 0,1 s), in LUFS."""
    k = k_weighted(x)
    block, hop = int(0.4 * SR), int(0.1 * SR)
    power = np.array([np.sum(np.mean(k[:, i:i + block] ** 2, axis=1)) for i in range(0, x.shape[1] - block, hop)])
    return power, -0.691 + 10 * np.log10(np.maximum(power, 1e-12))


def loudness(x):
    """Integrierte Lautheit nach ITU-R BS.1770 (mit Gating)."""
    power, level = block_levels(x)
    power = power[level > -70]
    if len(power) == 0:
        return -70.0
    gate = -0.691 + 10 * np.log10(np.mean(power)) - 10
    power = power[-0.691 + 10 * np.log10(power) > gate]
    return -0.691 + 10 * np.log10(np.mean(power))


wet = np.stack([convolve(room[0], room_ir(3)), convolve(room[1], room_ir(4))])
mix = dry + room + 0.20 * wet

# Tiefstes Rumpeln und Gleichanteil entfernen (unter 32 Hz).
spec = np.fft.rfft(mix, axis=1)
freq = np.fft.rfftfreq(N, 1.0 / SR)
spec *= np.clip((freq - 22) / 10, 0, 1)
mix = np.fft.irfft(spec, N, axis=1)

t_all = np.arange(N) / SR
mix *= np.minimum(1, np.maximum(0, (TOTAL - 0.05 - t_all) / 0.9))

before = loudness(mix)
gain = 10 ** ((TARGET_LUFS - before) / 20)
mix *= gain
peak = np.max(np.abs(mix))
if peak > PEAK_LIMIT:
    # Einzelne Spitzen (das Klack) weich abrunden statt alles leiser zu machen.
    knee = PEAK_LIMIT * 0.7
    over = np.abs(mix) > knee
    headroom = PEAK_LIMIT - knee
    mix[over] = np.sign(mix[over]) * (knee + headroom * np.tanh((np.abs(mix[over]) - knee) / headroom))
after = loudness(mix)

pcm = (np.clip(mix.T, -1, 1) * 32767).astype("<i2")
with wave.open(out, "wb") as w:
    w.setnchannels(2)
    w.setsampwidth(2)
    w.setframerate(SR)
    w.writeframes(pcm.tobytes())
print("Ton geschrieben: %s  (%.1f s, %.1f LUFS, Spitze %.1f dBFS; vor dem Angleichen %.1f LUFS, Spitze dann %.1f dBFS)"
      % (out, TOTAL, after, 20 * np.log10(np.max(np.abs(mix))), before, 20 * np.log10(peak)))

if STEMS:
    print("Stimme        lauteste 0,4 s   Spitze     (nach dem Angleichen, ohne Raum)")
    for name in sorted(stems):
        stem = stems[name].astype(np.float64) * gain
        _, level = block_levels(stem)
        print("  %-11s %8.1f LUFS  %6.1f dBFS" % (name, np.max(level), 20 * np.log10(np.max(np.abs(stem)) + 1e-12)))
