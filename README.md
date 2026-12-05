# Mouse Scan

**Assistive Software: den ganzen Windows-PC mit nur einem Taster bedienen.**

Mouse Scan ist für Menschen gemacht, die Maus und Tastatur nicht oder nur mit Mühe benutzen können – wegen einer
körperlichen Behinderung, einer Erkrankung oder im hohen Alter. Ein einziger Taster genügt (auch ein Kopf-, Fuß- oder
Blinzelschalter): im Internet surfen, schreiben, Videos schauen, Programme starten. Es geht darum, **Barrieren
abzubauen** – so viel wie möglich selbst tun zu können, ohne dass jemand anderes die Maus führt.

Die Software ist so aufgebaut, dass sie **möglichst einfach zu bedienen** ist und zugleich die Möglichkeit bietet, den
PC mit nur einer Taste **so effizient wie möglich** zu bedienen: Für den Anfang reicht eine einzige Regel (*jede
Bewegung des Tasters nimmt, was gerade leuchtet*). Wer geübt ist, stellt sich Tempo und Menüs selbst zusammen – auch
das nur mit dem Taster.

Zum Klicken läuft eine Linie über den Bildschirm – drücken hält sie an, eine zweite Linie bestimmt die Höhe, und das
Ziel steht. Kleine Knöpfe und Links zieht ein **Ziel-Magnet** an, damit man nicht pixelgenau treffen muss. Zum
Schreiben gibt es die **Wortampel**, eine Ein-Taster-Tastatur nach dem T9-Prinzip mit Ampelfarben und Wortvorhersage.

- 🖱 **Klicken** – Linien-Scan mit Ziel-Magnet, Seite zurück
- 🎯 **Erst zielen, dann wählen** – steht das Ziel, klickt ein kurzer Druck links; wer gedrückt hält, wählt
  *Rechtsklick · Doppelklick · Ziehen · Zeigen* und lässt los, wenn das Richtige leuchtet. Wer lieber vorher im Menü
  wählt, stellt das um
- 👆 **Hover** – der Mauszeiger folgt der Linie: Webseiten zeigen Vorschaubilder, Menüs und die Bedienleiste von
  Videos (z. B. YouTube) wie bei einer echten Maus
- ⇕ **Scrollen** – eigener Scroll-Modus: kurz tippen blättert weiter, die Scroll-Stelle ist markiert
- ✍ **Schreiben** – Wortampel mit Wortvorschlägen (ergänzt Wörter und schlägt das nächste Wort vor, lernt mit);
  öffnet sich von selbst, wenn in ein Eingabefeld geklickt wurde,
  und geht nach Enter (z. B. einer Suche) von selbst zurück zum Klicken
- 🎛 **Eine Regel** – jede Bewegung des Tasters nimmt, was gerade leuchtet. Zwei Bedienarten: *Halten & Loslassen*
  (Standard) und *Nur Tippen*
- 🪟 **Nichts wird verdeckt** – die Leiste reserviert ihren Platz wie die Taskleiste, Mitschreibzeile fürs Eingabefeld
- 🔌 **Jeder Taster** – USB-Interface, Maustaste, Gamepad/Xbox Adaptive Controller, Software-Schalter (EyeCommander)
- 🙈 **Ausblenden** – Taster lange halten blendet Mouse Scan aus (z. B. beim Film), ein Druck holt es zurück;
  bei Vollbild-Programmen geschieht das von selbst
- 🎚 **Eigenes Tempo für jeden Bereich** – Hauptauswahl, Klick-Auswahl, Listen, Linien, Zeilen, Tasten, Buchstaben:
  Eine Vorschau läuft, *Schneller* und *Langsamer* stellen es ein
- 🧩 **Eigene Menüs** – Reihenfolge ändern, Einträge herausnehmen, neue aus einer Auswahl mit Beschreibung aufnehmen
  (Lauter/Leiser, Wiedergabe, neuer Tab, Vollbild, Größer/Kleiner …)
- 🧭 **Einrichtung per Taster** – alles davon lässt sich ohne Maus und fremde Hilfe einstellen
- ⬆ **Ein-Klick-Installation** ohne Adminrechte, automatische Updates

> Konzept, Recherche und Designentscheidungen: [docs/KONZEPT.md](docs/KONZEPT.md)

![Klicken – Ruhezustand](docs/img/klicken-ruhe.png)
![Klicken – die Linie läuft](docs/img/klicken-linie.png)
![Das Ziel steht – der nächste Druck entscheidet, wie geklickt wird](docs/img/klick-ziel.png)
![Klick-Auswahl – am Ziel gedrückt halten](docs/img/klick-auswahl.png)
![Scroll-Modus](docs/img/scrollen.png)
![Wortampel – Farbzeilen laufen](docs/img/wortampel-zeilen.png)
![Wortampel – Wortvorschläge](docs/img/wortampel-woerter.png)
![Wortampel – Buchstabenebene (helles Design)](docs/img/wortampel-buchstaben-hell.png)
![Befehle („Feld 0“)](docs/img/wortampel-befehle.png)

<img src="docs/img/einrichtung-taster.png" width="420" alt="Einrichtung: Taster zweimal drücken"> <img src="docs/img/einrichtung-uebersicht.png" width="420" alt="Einrichtung: Übersicht – die Auswahl läuft von selbst">
<img src="docs/img/einrichtung-tempo.png" width="420" alt="Tempo eines Bereichs mit laufender Vorschau"> <img src="docs/img/einrichtung-menue.png" width="420" alt="Ein Menü anpassen: verschieben, herausnehmen, hinzufügen">

Die Bilder erzeugt die App selbst mit Beispieldaten: `MouseScan.exe --screenshots <Ordner>`.

## Installation

1. **[⬇ MouseScan-win-Setup.exe herunterladen](https://github.com/lonbirdfriend/Mousescan/releases/latest/download/MouseScan-win-Setup.exe)**
   und doppelklicken – fertig. Keine Adminrechte, .NET muss nicht installiert sein; Mouse Scan startet danach von
   selbst. (Alle Versionen: [Releases](https://github.com/lonbirdfriend/Mousescan/releases). Der „Source code“ dort
   ist nur der Quelltext – zum Benutzen braucht man ihn nicht.)
2. Beim ersten Start führt die **Einrichtung** durch drei Fragen – komplett mit dem Taster: Taster zweimal drücken,
   dann läuft die Auswahl (Tempo, Bedienart, Start mit Windows) langsam von selbst, und Drücken nimmt, was leuchtet.
   Später jederzeit wieder über *Mehr … → Einrichten* – dort lässt sich alles anpassen (siehe
   [Selbst anpassen](#selbst-anpassen)).

**Updates** kommen automatisch: Mouse Scan lädt sie im Hintergrund und installiert sie beim nächsten Start –
nie mitten in der Bedienung. Wer nicht warten will: Symbol im Infobereich → *Update jetzt installieren*.

**Autostart:** In der Einrichtung „Mit Windows starten“ mit *Ja* beantworten (oder später unter
*Einstellungen → Allgemein*), dann ist der PC gleich nach dem Anmelden mit dem Taster bedienbar.

Windows warnt beim ersten Start des Installers womöglich („Der Computer wurde durch Windows geschützt“), weil er
noch nicht signiert ist: *Weitere Informationen* → *Trotzdem ausführen*.
Deinstallieren: Windows-Einstellungen → Apps → Mouse Scan.

## Bedienung in Kürze (Bedienart „Halten & Loslassen“)

**Klicken**

1. Taster **kurz tippen** – eine senkrechte Linie läuft nach rechts.
2. **Drücken**, wenn sie über dem Ziel ist – eine waagerechte Linie läuft nach unten.
3. **Drücken**, wenn sie über dem Ziel ist – **das Ziel steht**, der Mauszeiger bleibt dort. Liegt ein Knopf oder Link
   knapp daneben, wird er grün eingerahmt und getroffen (Ziel-Magnet).
4. **Noch einmal kurz drücken** – es wird geklickt (Linksklick).

Die Linie bleibt genau dort stehen, wo sie beim Drücken ist. War sie schon zu weit: Taster **gedrückt halten** – sie
läuft langsam zurück, Loslassen übernimmt. Das gilt für beide Linien. Sehr langes Halten bricht ab.

**Klick-Auswahl:** Beim vierten Schritt entscheidet sich, *wie* geklickt wird. Wer am Ziel **gedrückt hält**, sieht
direkt am Ziel und in der Leiste *Linksklick · Rechtsklick · Doppelklick · Ziehen · Zeigen* laufen – **loslassen**
nimmt, was leuchtet. Bis zum Ende gehalten („✕ nicht klicken“) passiert nichts. „Ziehen“ nimmt die Stelle als Start
und lässt die Linien noch einmal für das Ziel laufen. Wer am Ziel gar nicht mehr drückt, klickt nicht – nach 20 s
ist Mouse Scan wieder im Ruhezustand.

**Klickart vorher wählen:** Wer fast nur links klickt, kann unter *Einrichten → Klicken* (oder *Einstellungen →
Klicken*) auf „vorher“ umstellen. Dann wird nach der zweiten Linie sofort geklickt – ein Druck weniger –, und
Doppelklick, Rechtsklick und Ziehen kommen wie gewohnt aus dem Menü.

**Hover:** Während die zweite Linie läuft, folgt ihr der Mauszeiger, und am Ziel bleibt er stehen. Webseiten und
Programme reagieren darauf wie auf eine echte Maus – Vorschaubilder, aufklappende Menüs, die Bedienleiste eines
Videos. „Zeigen“ in der Klick-Auswahl lässt den Zeiger dort stehen, ohne zu klicken.

**Alles andere:** Taster **halten** – in der Leiste laufen *Klicken · Scrollen · Schreiben · Seite zurück ·
Doppelklick · Rechtsklick · Mehr …* – **loslassen** nimmt, was leuchtet. Wer bis zum Ende hält, landet auf
„✕ schließen“ – loslassen, und nichts passiert.

**Mehr …** (Ziehen · Fenster wechseln · Programme · Esc · Fenster schließen · Ausblenden · Einrichten) läuft
**von selbst** – auch die Listen der Fenster und Programme. In Ruhe lesen, **drücken** nimmt, was leuchtet.

**Ausblenden:** Taster halten, bis die Markierung auf „✕“ steht, und dann noch 3 s weiter halten (ein Balken zeigt
den Fortschritt) – oder *Mehr … → Ausblenden*. **Ein Druck** auf den Taster blendet wieder ein. Startet ein Programm
im Vollbild (Film, Präsentation), blendet sich Mouse Scan einmal von selbst aus und kommt danach von selbst zurück.

**Scrollen**

„Scrollen“ öffnet den Scroll-Modus; das Zeichen ⇕ zeigt, wo gescrollt wird (Mitte des aktiven Fensters).

1. **Kurz tippen** – die Seite gleitet ein Stück nach unten. Zum Lesen einfach weitertippen.
2. **Halten** – es laufen *Runter · Hoch · Klicken · Andere Stelle*; **loslassen** nimmt, was leuchtet.
   „Klicken“ führt zurück zum Klick-Modus, „Andere Stelle“ wählt mit den Linien, wo gescrollt wird.

**Schreiben (Wortampel)**

1. **Halten** – erst die Wortvorschläge, dann die Farbzeilen laufen. **Loslassen** nimmt die Zeile.
2. Die Tasten der Zeile laufen von selbst. **Drücken** nimmt die Taste – kurz getippt schreibt sie den ersten Buchstaben.
3. Bleibt der Taster gedrückt, laufen die Buchstaben der Taste (etwas schneller als die Zeilen und Tasten –
   einstellbar). **Loslassen** schreibt.

**Kurz tippen** öffnet die Befehle (Feld 0): Leerzeichen · Löschen · Enter · Groß · Zahlen · Zeichen · Klicken · Mehr …

**Wortvorschläge** stehen in der blauen Zeile direkt über den Farben: Sie ergänzen das angefangene Wort oder schlagen
das nächste vor („guten“ → „Morgen“). Ein Vorschlag schreibt das ganze Wort samt Leerzeichen; die Vorschläge lernen
mit, was oft geschrieben wird.

In der Bedienart **„Nur Tippen“** läuft alles von selbst, und jedes Drücken nimmt, was gerade leuchtet – für alle,
denen Halten schwerfällt (Ausblenden dort: Taster aus dem Ruhezustand 3 s halten; steht das Ziel, läuft die
Klick-Auswahl von selbst, und Drücken nimmt). Die komplette Anleitung steht in der App unter
*Einstellungen → Hilfe*.

## Selbst anpassen

Alles hier geht **mit dem Taster**: *Mehr … → Einrichten* öffnet eine Übersicht, deren Auswahl langsam von selbst
läuft – Drücken nimmt, was leuchtet. Gespeichert wird erst mit „Fertig“. (Betreuende finden dasselbe mit der Maus
unter *Einstellungen*.)

**Tempo – für jeden Bereich einzeln.** Das Grundtempo (*Langsam · Mittel · Schnell*) gilt für alles. Davon ausgehend
lässt sich jeder Bereich schneller oder langsamer stellen: was man oft benutzt und gut kennt, darf schneller laufen.
Zu jedem Bereich läuft eine **Vorschau** im eingestellten Tempo; *Schneller* und *Langsamer* ändern es stufenweise,
*Passt so* übernimmt.

| Bereich | Was dort läuft |
|---|---|
| Hauptauswahl | Klicken · Scrollen · Schreiben … (beim Halten) |
| Klick-Auswahl | Linksklick · Rechtsklick · Doppelklick … (beim Halten am Ziel) |
| Listen | „Mehr …“, Fenster, Programme, Befehle und Wörter beim Schreiben |
| Linien | die beiden Linien beim Klicken |
| Tastatur: Zeilen / Tasten / Buchstaben | die drei Ebenen der Wortampel |

**Menüs – Reihenfolge und Inhalt.** Für *Hauptauswahl*, *Mehr …* und *Klick-Auswahl* gilt: Einträge nach vorn oder
hinten schieben, herausnehmen oder neue aus einer Auswahl aufnehmen – jeder mit einer kurzen Beschreibung. Fest sind
nur „Klicken“ vorn, „Mehr …“ am Ende und „Linksklick“ als erstes Feld der Klick-Auswahl, damit kurzes Tippen immer
dasselbe bedeutet. „Einrichten“ lässt sich verschieben, aber nicht entfernen.

Zur Auswahl stehen neben den Standard-Einträgen unter anderem: *Seite vor · Neu laden · Neuer Tab · Nächster Tab ·
Tab schließen · Vollbild · Wiedergabe/Pause · Lauter · Leiser · Ton aus/an · Größer · Kleiner · Enter · Nächstes Feld ·
Kopieren · Einfügen · Desktop zeigen · Mittelklick · Zeigen*. Lauter, Leiser, Größer und Kleiner bleiben nach dem
Auslösen markiert – noch einmal drücken (oder halten) stellt weiter.

**Für Betreuungspersonen:** `Strg + linke Alt + P` Pause · `Strg + linke Alt + E` Einstellungen · Symbol im Infobereich.
Tipp: Das Taster-Interface auf **F13–F24** stellen, dann bleibt die normale Tastatur frei.

## Mitmachen & Rückmeldungen

Mouse Scan soll im Alltag wirklich helfen – das gelingt nur mit Rückmeldungen aus der Praxis. **Wir freuen uns über
jeden Hinweis:** auf Fehler, auf Stellen, an denen die Bedienung hakt, und auf Dinge, die fehlen. Gern entwickeln wir
die Software für Nutzerinnen und Nutzer weiter – auch für einzelne Bedürfnisse (ein anderer Taster, ein eigener
Menüeintrag, ein anderes Tastatur-Layout).

- Fehler und Wünsche: [Issue anlegen](https://github.com/lonbirdfriend/Mousescan/issues) – am besten mit kurzer
  Beschreibung, was getan wurde und was passiert ist. Das Protokoll liegt unter `%APPDATA%\MouseScan\logs`.
- Eigene Änderungen: als Pull Request, siehe [Änderungen einbringen](#änderungen-einbringen).

## Andere Programme anbinden

```powershell
MouseScan.exe --signal tap      # oder: down | up | pause | settings | setup | mouse | keyboard | sleep | quit
```

Die Befehle gehen über die lokale Named Pipe `MouseScan.Switch` (nur für den angemeldeten Benutzer) –
geeignet für AutoHotkey, Stream Deck, Arduino-Taster oder Kamera-Schalter.

## Entwickeln

Voraussetzung: .NET 10 SDK, Windows.

```powershell
dotnet build MouseScan.slnx
dotnet test MouseScan.slnx
dotnet run --project src/MouseScan.App
./build/pack.ps1 -Version 0.2.0        # lokaler Installer nach artifacts/releases
```

| Ordner | Inhalt |
|---|---|
| `src/MouseScan.Core` | plattformunabhängige Logik: Scan-Navigator, Bedienarten, Wortampel, Linien-Scan, Klick-Auswahl, Ziel-Magnet, Menü-Katalog, Einrichtung, Filter, Wortvorhersage (automatisch getestet) |
| `src/MouseScan.App` | Windows-Teil: globale Taster-Erfassung, SendInput, UI Automation, AppBar, Oberfläche, Updates |
| `tests/` | xUnit-Tests des Kerns |
| `build/` | Paketierung (`pack.ps1`), Icon-Erzeugung |
| `.github/workflows` | CI (Build + Test) und Release (Installer + Update-Feed) |

### Änderungen einbringen

Nach `main` wird nicht direkt gepusht. Jede Änderung läuft über einen Pull Request:

```powershell
git switch -c mein-thema main          # eigener Zweig
git push -u origin mein-thema          # GitHub zeigt den Link zum Pull Request
```

Für jeden Pull Request baut und testet die CI (Prüfung **„Bauen und Testen“**). Ist sie grün, wird der Pull Request
auf GitHub von Hand über **Merge** bestätigt – erst dann ist die Änderung in `main`.

Erzwungen wird das durch eine Schutzregel für `main` (GitHub: *Settings → Rules → Rulesets*): Pull Request nötig,
Prüfung „Bauen und Testen“ muss bestanden sein, kein Force-Push, kein Löschen. Soll zusätzlich eine zweite Person
freigeben, dort „Required approvals“ auf 1 setzen (den eigenen Pull Request kann man auf GitHub nicht selbst freigeben).

Jeder Pull Request baut außerdem probeweise den Installer (Prüfung „Installer (Probe)“). Die `Setup.exe` dieses
Stands liegt fünf Tage als Artefakt am CI-Lauf und lässt sich so vor dem Mergen ausprobieren. Dieselbe Prüfung liest
auch die Skripte des Release-Workflows ein (`build/check-workflows.ps1`), damit ein Fehler dort nicht erst beim
Veröffentlichen auffällt.

### Release veröffentlichen

Ein Release entsteht aus einem Tag auf `main` – also erst, wenn alles per Pull Request gemergt ist:

```powershell
git switch main
git pull
git tag v0.2.0
git push origin v0.2.0
```

GitHub Actions prüft Version und Stand (nur `main`), testet, erzeugt mit [Velopack](https://velopack.io) den Installer
und veröffentlicht das Release samt Update-Feed. Erst dann erscheint unter *Releases* die `MouseScan-win-Setup.exe`
– ein Tag allein zeigt dort nur den Quelltext als ZIP. Schlägt der Lauf fehl (Reiter *Actions*), gibt es kein
Release; nach der Korrektur eine neue Version taggen. Installierte Versionen holen es sich von selbst; die Update-Quelle
wird beim Bauen automatisch auf dieses Repository gesetzt. Eine Version mit Zusatz (`v0.3.0-beta.1`) wird als
Vorabversion veröffentlicht und nur an Installationen verteilt, die „Vorabversionen erhalten“ eingeschaltet haben.

Optional: Code-Signatur (z. B. Azure Trusted Signing) in `release.yml` aktivieren, um SmartScreen-Warnungen zu vermeiden.

**Updates lokal testen** (ohne GitHub): zwei Versionen in denselben Ordner packen, die ältere als portable Fassung
starten – sie findet die neuere über den Ordner als Update-Quelle.

```powershell
./build/pack.ps1 -Version 0.9.1 -RepoUrl C:\Temp\feed -OutputDir C:\Temp\feed   # Portable.zip sichern und entpacken
./build/pack.ps1 -Version 0.9.2 -RepoUrl C:\Temp\feed -OutputDir C:\Temp\feed
```

## Datenschutz

Alles bleibt lokal. Gelernte Wörter liegen in `%APPDATA%\MouseScan\woerter.json`; in Passwortfeldern wird nichts
gelernt oder angezeigt. Netzwerkzugriff nur für die Update-Prüfung (abschaltbar).

## Lizenz

Noch festzulegen.
