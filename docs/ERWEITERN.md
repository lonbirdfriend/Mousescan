# Mouse Scan erweitern: eigene Tastaturen und Eingabegeräte

Mouse Scan lässt sich an zwei Stellen erweitern, ohne den Programmcode anzufassen:

1. **Eigene Tastaturen** – eine Datei beschreibt Reihen, Tasten, Aussehen und was jede Taste tut: Buchstaben, ganze
   Sätze, Tastenkürzel, Webseiten, verschachtelte Gruppen, Symbole und Bilder.
2. **Eigene Eingabegeräte** – jeder Taster, Joystick, Sensor oder jedes Programm wird zu einem *Eingang* mit einer
   *Aufgabe*: zweiter Taster, „Weiter“, Pause, Mauszeiger, Tastenkürzel … Geräte, die Mouse Scan nicht kennt, melden
   sich über ein einfaches Textprotokoll.

Für Nutzerinnen und Nutzer bleibt die Bedienung dabei gleich: ein Taster, eine Regel – *drücken nimmt, was leuchtet*.
Die Erweiterungen sind Werkzeuge für Assistierende, Therapeutinnen, Bastler und Entwicklerinnen.

- [Eigene Tastaturen](#eigene-tastaturen)
  - [Schnellstart](#schnellstart)
  - [Aufbau einer Tastatur-Datei](#aufbau-einer-tastatur-datei)
  - [Was eine Taste tun kann](#was-eine-taste-tun-kann)
  - [Aussehen](#aussehen)
  - [Prüfen und Vorschau](#prüfen-und-vorschau)
  - [Gute Tastaturen bauen](#gute-tastaturen-bauen)
- [Eigene Eingabegeräte](#eigene-eingabegeräte)
  - [Begriffe: Eingang, Aufgabe, Stufe](#begriffe-eingang-aufgabe-stufe)
  - [Welche Geräte gehen?](#welche-geräte-gehen)
  - [Aufgaben](#aufgaben)
  - [Stufen und Achsen](#stufen-und-achsen)
  - [Die Schnittstelle für eigene Geräte und Programme](#die-schnittstelle-für-eigene-geräte-und-programme)
  - [Zuordnungen direkt in der Einstellungsdatei](#zuordnungen-direkt-in-der-einstellungsdatei)
- [Für Entwickler: wo was im Code liegt](#für-entwickler-wo-was-im-code-liegt)

---

## Eigene Tastaturen

### Schnellstart

1. *Einstellungen → Tastatur → „Ordner der eigenen Tastaturen öffnen“* (Windows: `%APPDATA%\MouseScan\layouts`,
   Mac: `~/Library/Application Support/MouseScan/layouts`).
2. Eine Beispiel-Datei aus [`docs/beispiele/tastaturen`](beispiele/tastaturen) hineinkopieren – z. B.
   [`gespraech.json`](beispiele/tastaturen/gespraech.json) (ganze Sätze mit einem Druck) oder
   [`medien-und-web.json`](beispiele/tastaturen/medien-und-web.json) (Musik, Videos, Lieblingsseiten).
3. *Einstellungen → Tastatur → Layout* die neue Tastatur wählen, speichern.
4. Datei ändern und speichern – **Mouse Scan lädt sie sofort neu**. Fehler stehen in den Einstellungen unter
   *Tastatur* und im Protokoll, jeweils mit Reihe und Taste.

Tipp: In Visual Studio Code gibt es mit dem mitgelieferten Schema Vervollständigung und Fehlermarkierung. Dazu als
erste Zeile in die Datei: `"$schema": "https://raw.githubusercontent.com/lonbirdfriend/Mousescan/main/docs/schema/tastatur.schema.json",`

### Aufbau einer Tastatur-Datei

```json
{
  "id": "meine-tastatur",
  "name": "Meine Tastatur",
  "description": "Wofür sie gedacht ist.",
  "author": "Name",
  "style": { "key": "#1F2937", "text": "#F9FAFB", "corner": 18 },
  "rows": [
    {
      "name": "Antworten", "color": "#16A34A", "symbol": "💬",
      "keys": [
        { "label": "Ja", "text": "Ja. ", "icon": "👍" },
        { "label": "Nein", "text": "Nein. ", "icon": "👎" }
      ]
    },
    {
      "name": "Trinken", "color": "#2563EB", "symbol": "☕",
      "keys": [
        { "label": "Getränke", "icon": "☕", "group": [
          { "label": "Wasser", "text": "Ich möchte bitte Wasser. " },
          { "label": "Tee", "text": "Ich möchte bitte einen Tee. " }
        ] }
      ]
    }
  ]
}
```

So läuft sie: **Reihen** sind die oberste Ebene (wie die Farbzeilen der Wortampel). Wird eine Reihe gewählt, laufen
ihre **Tasten**; eine Taste mit `group` öffnet eine weitere Ebene – beliebig tief (bis 6 Ebenen). Davor stehen immer
die *Befehle* (Leerzeichen, Löschen, Enter …) und – wenn eingeschaltet – die *Wortvorschläge*. Bedient wird jede
Ebene genau wie die eingebauten Tastaturen: Halten & Loslassen oder Nur Tippen, mit allen Tempo-Einstellungen.

| Feld | Bedeutung |
|---|---|
| `id` | Eindeutige Kennung. Fehlt sie, gilt der Dateiname. Gleiche Kennung wie eine eingebaute Tastatur = ersetzt sie. |
| `name`, `description`, `author`, `version` | Anzeige in den Einstellungen. |
| `words` | `false` = kein Band mit Wortvorschlägen (z. B. für eine Medien-Tastatur). Fehlt es, gilt die Einstellung. |
| `style` | Aussehen, siehe [Aussehen](#aussehen). |
| `rows[].name`, `color`, `symbol` | Name (wird vorgelesen), Farbe und Zeichen im Licht vor der Reihe. |
| `rows[].height` | Höhe im Verhältnis zu den anderen Reihen (1 = normal, 1.5 = größer). |
| `rows[].indent`, `keys[].width` | Einrückung und Tastenbreite – für Tastaturen in Form einer Computertastatur. |
| `rows[].keyColor`, `textColor` | Farben aller Tasten dieser Reihe. |

### Was eine Taste tun kann

Jede Taste hat **genau eine** Aufgabe:

| Feld | Was passiert | Beispiel |
|---|---|---|
| `chars` | Schreibt ein Zeichen; mehrere Zeichen laufen nacheinander (wie bei der Wortampel). | `"chars": ["a", "b", "c"]` |
| `text` | Schreibt genau diesen Text – Wörter, Sätze, Emojis. | `"text": "Guten Morgen! "` |
| `hotkey` | Drückt ein Tastenkürzel. | `"hotkey": "Strg+C"` |
| `command` | Ein Tastatur-Befehl: `Backspace`, `Enter`, `Left`, `Right`, `Up`, `Down`, `Tab`, `Escape`, `DeleteWord`, `Home`, `End`, `Undo`, `SelectAll`, `Copy`, `Paste`. | `"command": "Enter"` |
| `url` | Öffnet eine Webseite oder E-Mail (nur `http`, `https`, `mailto`). | `"url": "https://www.dwd.de"` |
| `group` | Öffnet weitere Tasten. `"stay": true` lässt die Gruppe nach einer Wahl offen. | `"group": [ … ]` |
| `action` | `shift` (groß/klein), `layer` (andere Tastatur-Ebene, Ziel in `layer`), `mouse` (zum Klicken), `hide` (ausblenden). | `"action": "mouse"` |

Dazu für alle Tasten: `label` (Beschriftung), `speak` (Ansage), `repeat` (wiederholen, solange gehalten – für
Lauter, Löschen), `shift` (Zeichen mit Umschalt), `number` (kleine Nummer).

**Tastenkürzel** schreibt man mit `+`, deutsch oder englisch: `Strg`/`Ctrl`, `Umschalt`/`Shift`, `Alt`/`Option`,
`Win`/`Cmd`, dazu **`Mod`** = Strg unter Windows und ⌘ auf dem Mac (`Mod+C` kopiert auf beiden Systemen). Haupttaste:
ein Buchstabe, eine Ziffer, ein Satzzeichen, `F1`–`F24` oder `Enter`, `Tab`, `Esc`, `Leertaste`, `Rücktaste`, `Entf`,
`Einfg`, `Pos1`, `Ende`, `BildAuf`, `BildAb`, `Links`, `Rechts`, `Hoch`, `Runter`, `Druck`, `Lauter`, `Leiser`,
`Stumm`, `PlayPause`, `NextTrack`, `PrevTrack`.

### Aussehen

| Feld | Wirkung |
|---|---|
| `style.key`, `style.text` | Hintergrund- und Schriftfarbe aller Tasten |
| `style.font` | Schriftart (fehlt sie auf dem Rechner, gilt die normale) |
| `style.corner`, `style.gap` | Eckenrundung und Abstand in Pixeln |
| `style.lights` | `false` = ohne farbiges Licht vor den Reihen |
| `style.stripes` | `false` = ohne Farbstreifen oben auf den Tasten |
| `style.textScale` | Schriftgröße, 1 = normal |
| `keys[].icon` | großes Symbol (Emoji oder Zeichen) |
| `keys[].image` | Bild (PNG, JPG), Pfad relativ zur Tastatur-Datei – z. B. Fotos von Menschen oder Dingen |
| `keys[].hint` | kleine zweite Zeile |
| `keys[].color`, `textColor` | Farben einer einzelnen Taste |

Vorrang: Taste vor Reihe vor Tastatur vor Farbschema. **Die Markierung sieht immer gleich aus** (weiße Fläche,
schwarzer Doppelrahmen, Ablaufbalken) – sie muss auf jeder Tastatur sofort zu finden sein und lässt sich deshalb
nicht umgestalten.

### Prüfen und Vorschau

Mouse Scan prüft jede Datei beim Laden und erklärt Fehler mit Ort, z. B.
*„Fehler in meine.json, Reihe 2 („Wünsche“), Taste 3: Das Tastenkürzel … – „Hyper“ ist keine Zusatztaste“*.
Fehler verhindern das Laden dieser einen Datei; Hinweise (z. B. „14 Tasten in einer Reihe – lange Wartezeit“) nicht.

Ohne Mouse Scan zu starten – Prüfung plus Bilder der Leiste (Ruhe, Reihen, Tasten, geöffnete Gruppe):

```powershell
MouseScan.exe --keyboard-preview meine-tastatur.json vorschau
```

### Gute Tastaturen bauen

- **Wenige Felder pro Ebene.** Jedes Feld kostet einen Takt Warten. Bis etwa 6–8 Tasten pro Reihe oder Gruppe; mehr
  lieber in Gruppen aufteilen. Häufiges nach vorn.
- **Gleiche Dinge an gleiche Stellen.** Wer eine Tastatur täglich nutzt, lernt die Wege auswendig.
- **Text mit Leerzeichen am Ende** (`"Ja. "`), dann kann direkt weitergeschrieben werden.
- **Farbe nie allein** – Reihen haben ein Symbol, Tasten eine Beschriftung.
- **Gemeinsam ausprobieren.** Die Person, die die Tastatur nutzt, entscheidet, was drauf gehört.

---

## Eigene Eingabegeräte

### Begriffe: Eingang, Aufgabe, Stufe

- Ein **Eingang** ist alles, was ein Gerät meldet: eine Taste, eine Maustaste, ein Knopf am Gamepad, eine Achse eines
  Joysticks, ein Sensorwert. Tasten melden 0 oder 1, Achsen Werte von −1 bis 1.
- Eine **Zuordnung** verbindet einen Eingang mit einer **Aufgabe** – z. B. *Fußschalter → Pause*.
- Mehrere Zuordnungen auf demselben Eingang bilden **Stufen** – z. B. *leicht blasen → Weiter, fest blasen → Taster*.

Der **Haupttaster** wird wie bisher unter *Einstellungen → Taster* eingelernt. Alles Weitere steht unter
*Einstellungen → Geräte*: „Neuen Eingang einlernen …“, am Gerät drücken oder bewegen, Aufgabe wählen, speichern. Die
**Live-Anzeige** darunter zeigt alles, was gerade ankommt – praktisch, um ein Gerät zu prüfen und Schwellen zu finden.

### Welche Geräte gehen?

Fast alle assistiven Eingabegeräte melden sich am Computer als Tastatur, Maus oder Joystick – Mouse Scan versteht alle
drei. Was sich nicht so meldet, kommt über die [Schnittstelle](#die-schnittstelle-für-eigene-geräte-und-programme).

| Gerät | Beispiele | meldet sich als | in Mouse Scan |
|---|---|---|---|
| Taster mit USB- oder Bluetooth-Interface | AbleNet Hitch / Blue2, Origin Swifty, Pretorian, Tecla | Tastatur (Leertaste, Enter, 1–4 …), Maus oder Joystick | Haupttaster oder weiterer Eingang `key:…`, `mouse:…`, `joy:…` |
| Xbox Adaptive Controller (+ Logitech Adaptive Gaming Kit) | 19 Buchsen, Trigger, Sticks | Xbox-Controller | `xinput:1:a`, `xinput:1:rt` (Trigger 0…1), Sticks als Achsen |
| PlayStation Access, andere Gamepads und Joysticks | auch Mund-Joysticks (QuadStick, IntegraMouse im Joystick-Modus) | HID-Joystick | `joy:1:b3`, Achsen `joy:1:x` …, Steuerkreuz `joy:1:pov-up` |
| Saug-Blas-Schalter | Origin Breeze, Sip/Puff mit Interface | Tastatur/Maus/Joystick oder Klinke | Tasten direkt; mit Drucksensor als Stufen |
| Microsoft Adaptive Accessories, Fußschalter, Makey Makey | Adaptive Hub, X-keys, PCsensor | Tastatur/Maus | `key:…`, `mouse:…` |
| Kopfmaus, Rollstuhl-Bluetooth-Maus | HeadMouse Nano, Quha Zono, GlassOuse, R-net | Maus | bewegen den Zeiger von selbst; Klicktaster als Taster |
| Kamera-Gesten, Geräusch-, EMG-, BCI-Schalter | Project Gameface, EyeCommander, OpenBCI | Software | über die Schnittstelle (`ext:…`) oder als simulierte Taste (*Taster → Simulierte Tastendrücke anderer Programme akzeptieren*) |
| Eigenbau | Arduino, ESP32, Raspberry Pi | seriell oder Netzwerk | über die Schnittstelle (`ext:…`) |

Auf dem Mac stehen derzeit Haupttaster (Taste, Maustaste) und eigene Geräte über die Schnittstelle zur Verfügung;
Joysticks und Gamepads als weitere Eingänge gibt es bisher nur unter Windows.

### Aufgaben

| Aufgabe | Wirkung |
|---|---|
| **Taster** | Wirkt genau wie der Haupttaster (Halten, Loslassen, alles). Mehrere Geräte als Taster zählen wie einer. |
| **Weiter** | Zwei-Taster-Scan: Die Markierung springt sofort ein Feld weiter, der Taster wählt. |
| **Pause** | Pause an/aus – wirkt auch in der Pause, damit man wieder herauskommt. |
| **Zum Klicken / Zum Schreiben** | Modus wechseln. |
| **Ausblenden / einblenden** | Mouse Scan verbergen bzw. zurückholen. |
| **Klick** | Klick dort, wo der Mauszeiger steht (`Left`, `Right`, `Double`, `Middle`) – ideal mit Kopfmaus oder Joystick. |
| **Tastenkürzel**, **Text** | z. B. ein Fußschalter für `Enter` oder ein Knopf für „Hallo!“. |
| **Mauszeiger links/rechts, hoch/runter** | Eine Achse bewegt den Zeiger – je weiter ausgelenkt, desto schneller. Mit *Totzone* (Mitte ohne Wirkung) und *Geschwindigkeit* (negativ = umgekehrt). |
| **Scrollen** | Eine Achse scrollt. |
| **Einstellungen öffnen**, **nichts** | „nichts“ zeigt den Eingang nur in der Live-Anzeige. |

### Stufen und Achsen

- **Schwelle:** Ab diesem Wert gilt ein Eingang als gedrückt (Tasten: 0,5). Achsen liefern −1 bis 1; eine **negative
  Schwelle** meint die Gegenrichtung – so werden aus einem Saug-Blas-Sensor zwei Eingänge (−0,5 = Saugen, 0,5 = Blasen).
- **Hysterese:** Losgelassen ist erst, wenn der Wert etwas unter die Schwelle fällt – ein Wert genau an der Schwelle
  flattert nicht.
- **Stufen:** Mehrere Zuordnungen auf demselben Eingang in derselben Richtung, z. B. 0,3 = *Weiter* und 0,8 = *Taster*.
  Weil man auf dem Weg zur festen Stufe die leichte durchläuft, gilt eine Stufe erst, wenn
  1. die **oberste Stufe** erreicht ist – sie gilt sofort, Halten ist möglich,
  2. eine Stufe **eine Weile gehalten** wird (*Geräte → Stufen: so lange halten*, Standard 0,3 s) – sie gilt dann,
     solange weiter gehalten wird,
  3. oder **losgelassen** wird, bevor eine Stufe galt – dann zählt die höchste erreichte als kurzer Druck.

Alle Filter des Haupttasters (Prellen, Wackler, Wiederholsperre) gelten auch für Eingänge mit der Aufgabe *Taster*.

### Die Schnittstelle für eigene Geräte und Programme

Eigene Geräte und Programme schicken **eine Textzeile pro Nachricht** – über drei Wege, überall dasselbe Protokoll:

| Weg | Wofür | Einrichten |
|---|---|---|
| **Netzwerk, nur dieser Rechner** (`127.0.0.1`, Port 47811) | Programme in jeder Sprache: Python, Node, Kamera-Erkennung, BCI-Software | *Geräte → Netzwerk-Schnittstelle* einschalten |
| **Seriell** (USB) | Arduino, ESP32, Mikrocontroller | *Geräte → Serielle Geräte*: z. B. `COM3` (Mac: `/dev/cu.usbmodem1101`), Standard 115200 Baud |
| **Named Pipe** `MouseScan.Switch` (Windows) | Skripte, AutoHotkey, Stream Deck | immer an (abschaltbar unter *Taster*) – z. B. `MouseScan.exe --signal "fuss down"` |

**Nachrichten:**

```text
mousescan 1 kamera     Begrüßung (Netzwerk: Pflicht als erste Zeile; das Wort danach ist ein freier Name)
down | up | tap        der Haupttaster
fuss down              Eingang „ext:fuss“ gedrückt   (auch: fuss 1, fuss on)
fuss up                … losgelassen                 (auch: fuss 0, fuss off)
druck 0.73             Eingang „ext:druck“ mit Wert (−1 … 1) – für Stufen und Achsen
action pause           Aufgabe direkt: pause, settings, mouse, keyboard, sleep, wake, next, setup
# Kommentar            wird ignoriert
```

Namen bestehen aus `a–z`, `0–9`, `_ . -` (höchstens 32 Zeichen). Eigene Eingänge erscheinen in Mouse Scan als
`ext:<name>` und werden unter *Geräte* wie jedes andere Gerät eingelernt und zugeordnet. Über das Netzwerk antwortet
Mouse Scan auf die Begrüßung mit `ok mousescan 1` und auf fehlerhafte Zeilen mit `fehler …`.

**Sicherheit:** Die Netzwerk-Schnittstelle ist standardmäßig aus und lauscht nur auf diesem Rechner. Die Begrüßung
als erste Zeile schließt Webseiten aus – ein Browser kann nur HTTP-Anfragen schicken, deren erste Zeile nie
`mousescan 1` lautet. **Verliert ein Gerät die Verbindung** (Kabel gezogen, Programm abgestürzt), lässt Mouse Scan
alles los, was dieses Gerät gedrückt hielt.

**Beispiele:**

- [`mousescan_client.py`](beispiele/geraete/mousescan_client.py) – Python ohne Zusatzpakete, als Vorlage für eigene
  Erkennung (Kamera, Mikrofon, EMG, BCI).
- [`arduino-taster.ino`](beispiele/geraete/arduino-taster/arduino-taster.ino) – zwei Klinken-Taster und ein
  Drucksensor (für Stufen) am Arduino.
- PowerShell, einmal kurz drücken: `MouseScan.exe --signal tap`

### Zuordnungen direkt in der Einstellungsdatei

Alles, was die Seite *Geräte* einstellt, steht in `settings.json` unter `Controllers` – nützlich, um eine Einrichtung
auf einen anderen Rechner zu übertragen:

```json
"Controllers": {
  "Bindings": [
    { "Signal": "joy:1:b2", "Name": "Fußschalter", "Role": "Pause" },
    { "Signal": "ext:druck", "Name": "leicht blasen", "Role": "Next", "Threshold": 0.3 },
    { "Signal": "ext:druck", "Name": "fest blasen", "Role": "Switch", "Threshold": 0.8 },
    { "Signal": "xinput:1:lx", "Role": "PointerX", "DeadZone": 0.15, "Speed": 900 },
    { "Signal": "key:0x7c", "Name": "F13", "Role": "Hotkey", "Argument": "Enter" }
  ],
  "ApiEnabled": true,
  "ApiPort": 47811,
  "Serial": [ { "Port": "COM3", "Baud": 115200 } ],
  "LevelSettleMs": 300
}
```

Schreibweise der Eingänge:

| Eingang | Bedeutung |
|---|---|
| `key:0x20` | Taste (Windows-Tastencode, hexadezimal – am einfachsten einlernen) |
| `mouse:right`, `mouse:middle`, `mouse:x1`, `mouse:x2` | Maustasten (die linke bleibt frei für die Maus) |
| `xinput:1:a` … | Xbox-Controller 1–4: `a b x y lb rb back start ls rs up down left right`, `lt rt` (0…1), `lx ly rx ry` (−1…1) |
| `joy:1:b3`, `joy:1:x`, `joy:1:pov-up` | Joystick/Gamepad 1–16: Tasten `b1`–`b32`, Achsen `x y z r u v`, Steuerkreuz `pov-up/-down/-left/-right` |
| `ext:name` | eigene Geräte und Programme über die Schnittstelle |

---

## Für Entwickler: wo was im Code liegt

| Bereich | Datei |
|---|---|
| Tastatur-Format, Laden | `src/MouseScan.Core/Keyboard/KeyboardLayout.cs` |
| Prüfung mit Fehlertexten | `src/MouseScan.Core/Keyboard/LayoutValidator.cs` |
| Tastenkürzel | `src/MouseScan.Core/Keyboard/KeyChord.cs` |
| Tasten → Scan-Ebenen | `KeyboardController.CustomItem` |
| Eingänge, Zuordnungen, Aufgaben | `src/MouseScan.Core/Input/Controllers.cs` |
| Schwellen, Stufen, Achsen, Einlernen | `src/MouseScan.Core/Input/InputRouter.cs` |
| Protokoll, Netzwerk, seriell | `src/MouseScan.Core/Input/SignalProtocol.cs`, `SignalTransports.cs`, `ExternalInputs.cs` |
| Windows-Treiber | `SwitchInputHub` (Tasten, Maus, XInput), `JoystickDriver` (alle HID-Joysticks) |
| Zwei-Taster-Scan | `ScanNavigator.Advance` |
| Darstellung | `DockView` (`Card`, `GroupCard`, `KeyLook`) |

**Ein neuer Gerätetreiber** meldet nur Werte: `router.Report("meinGeraet:1:knopf", 1, zeit)` (Tasten 0/1, Achsen
−1…1) und optional `router.Describe(...)` für einen lesbaren Namen. Fragt er `router.Wants("meinGeraet:")`, arbeitet er
nur, wenn das Gerät zugeordnet oder die Live-Anzeige offen ist. Alles andere – Schwellen, Stufen, Aufgaben,
Einlernen, Live-Anzeige – kommt vom Router. Tests: `tests/MouseScan.Core.Tests/ExtensionTests.cs`.
