# Mouse Scan – Konzept

Ziel: Menschen mit schweren Körperbehinderungen bedienen den **ganzen Windows-PC mit einem einzigen Taster**.
Verfügbare Signale: *gedrückt*, *losgelassen* und die Dauer dazwischen.

Mouse Scan ist assistive Software. Es geht um den Abbau von Barrieren: selbst surfen, schreiben, Videos schauen, ohne
dass jemand anderes die Maus führt. Die Software ist so aufgebaut, dass sie möglichst einfach zu bedienen ist und
zugleich die Möglichkeit bietet, den PC mit nur einer Taste so effizient wie möglich zu bedienen – einfach ist der
Standard, Effizienz kommt durch Anpassung dazu (Tempo je Bereich, eigene Menüs), nie durch versteckte Gesten.

Dieses Dokument fasst Recherche, Designentscheidungen und offene Punkte zusammen. Nach zwei Iterationen mit
unabhängigem Usability-Review folgte ein Praxistest, der zu einer deutlichen Vereinfachung führte: zwei statt vier
Bedienarten, Linien-Scan als Hauptweg zum Klicken, kürzere Menüs. Maßstab: Auch ältere Menschen sollen ohne lange
Gewöhnung zurechtkommen.

---

## 1. Recherche: Was gibt es schon?

| Lösung | Plattform | Was sie gut macht | Grenzen für unseren Zweck |
|---|---|---|---|
| **Windows-Bildschirmtastatur** (Scan-Modus) | Windows | eingebaut, kostenlos | nur Tastatur, kein Maus-/Element-Scan, kaum einstellbar |
| **Grid 3** (Smartbox) | Windows | Profi-UK-Software, Computer-Steuerung per Switch, „Radar“-Maus | kommerziell, komplex, teuer |
| **OptiKey** | Windows, Open Source (GPL-3.0) | hervorragende Bildschirmtastatur | auf Augensteuerung ausgelegt, Taster-Scanning nur am Rand |
| **SwitchWedge / ClickScan** | Windows, frei | Auto-Scan für Taster-Interfaces | veraltet, keine Elementerkennung |
| **iOS Switch Control** | Apple | Element-Scan, Punkt-Scan mit Fadenkreuz, „Hold Duration“, „Ignore Repeat“ | nur Apple-Geräte |
| **Android Switch Access** | Android | Element-, Gruppen- und **Punkt-Scan** (Linien), Kamera-Schalter | nur Android |
| **Ace Centre** (EyeCommander, pasco, Echo) | Windows/iOS, teils Open Source | Blinzeln als Schalter, auditives Scannen | Ergänzung, keine PC-Steuerung |

**Erkenntnisse, die ins Design eingeflossen sind**

- Mobilsysteme erkennen Bedienflächen und scannen sie direkt. Unter Windows melden Programme und Webseiten ihre
  Bedienflächen aber sehr unterschiedlich gut – ein reiner Element-Scan war im Praxistest unzuverlässig.
- Der Linien-/Punkt-Scan funktioniert dagegen überall gleich. Mouse Scan nutzt ihn als Hauptweg und die erkannten
  Bedienflächen nur als Hilfe beim Treffen (**Ziel-Magnet**).
- Etablierte Filter: *Hold Duration* (Mindestdruck), *Ignore Repeat* (Wiederholsperre), Reaktionsausgleich.
- Nicht jeder kann kontrolliert halten → neben „Halten & Loslassen“ gibt es „Nur Tippen“. Mehr Varianten
  machten die Bedienung im Test schwerer zu erklären, nicht leichter.

Quellen: [OptiKey](https://github.com/OptiKey/OptiKey) ·
[SwitchWedge](https://sites.google.com/site/jamjolu/Home/switchwedge) ·
[ClickScan](https://sites.google.com/site/jamjolu/clickscan) ·
[Android Switch Access](https://support.google.com/accessibility/android/answer/6301497) ·
[iOS Switch Control](https://support.apple.com/guide/iphone/set-up-switch-control-iph400b2f114/ios) ·
[Grid 3 Maus/Zeiger](https://hub.thinksmartbox.com/knowledgebase/mouse-and-pointer-settings-in-grid-3) ·
[Windows: Bildschirmtastatur](https://support.microsoft.com/en-us/help/14202) ·
[Ace Centre](https://acecentre.org.uk/resources/echo) ·
[Switch access scanning (Wikipedia)](https://en.wikipedia.org/wiki/Switch_access_scanning) ·
[UI Automation Security (uiAccess)](https://learn.microsoft.com/windows/win32/winauto/uiauto-securityoverview) ·
[Velopack + GitHub Actions](https://docs.velopack.io/distributing/github-actions)

---

## 2. Grundprinzipien

1. **Eine Regel für alles.** *Jede Bewegung des Tasters nimmt, was gerade leuchtet.* Tastatur und alle Menüs laufen
   über denselben `ScanNavigator` – wer eine Ebene bedienen kann, kann alle bedienen. Es gibt keine versteckten
   Gesten (kein „1,5 s halten = zurück“), die man auswendig wissen müsste.
2. **Fehler dürfen nichts kosten.** Am **Ende** jeder Ebene steht ein neutrales Feld (✕ schließen / ↩ zurück):
   Wer zu lange hält oder nichts trifft, landet dort, und nichts passiert. Zeitablauf schließt ohne Aktion, nach
   einem Moduswechsel wird das folgende Loslassen verschluckt.
3. **Das Wichtigste zuerst, wenig Auswahl.** Kurz tippen macht in jedem Modus das Häufigste: klicken, ein Stück
   weiterscrollen, Befehle öffnen. Die Menüs enthalten nur, was im Alltag gebraucht wird; Seltenes liegt unter „Mehr …“.
4. **Feste Reihenfolgen.** Positionen ändern sich nie von selbst – Rhythmus und Gewöhnung zählen mehr als ein
   theoretisch kürzerer Weg. Die Zeile mit den Wortvorschlägen ist deshalb immer da (auch wenn gerade nichts passt),
   damit die Farbzeilen ihre Zeiten behalten. Wer die Reihenfolge ändern will, legt sie selbst fest (Abschnitt 4,
   „Eigene Menüs“) – danach bleibt sie wieder, wie sie ist.
5. **Farbe nie allein.** Jede Wortampel-Zeile hat Farbe **und** Form (● ▲ ■ ◆) **und** Position/Nummer.
6. **Nichts verdecken.** Die Leiste meldet sich als Windows-AppBar an; maximierte Fenster rücken darüber.
7. **Die Leiste sagt, was zu tun ist.** Beim Linien-Scan steht groß da, was gerade passiert und was Drücken bewirkt.
8. **Selbst einrichten können.** Die Einrichtung (Taster, Tempo je Bereich, Menüs, Bedienart) läuft komplett über
   den einen Taster.
   Assistierende sind Nutzer zweiter Ordnung: Ein-Klick-Installation, Pause, die von selbst endet, Einstellungsfenster
   für die Feinheiten.

---

## 3. Bedienung

Es gibt zwei Bedienarten. Frühere Versionen hatten vier (Automatisch, Wortampel, Invers, Schritt) mit zusätzlichen
Halte-Gesten – das war im Test schwer zu durchschauen und wurde gestrichen.

| Bedienart | Ablauf | Für wen |
|---|---|---|
| **Halten & Loslassen** (Standard) | Wird der Taster gedrückt, läuft die Markierung, **solange er gehalten wird** – Loslassen nimmt, was leuchtet. Eine Ebene, die beim Loslassen beginnt, läuft **von selbst** – Drücken nimmt. Kurz tippen nimmt das erste Feld („Feld 0“): im Klick-Modus *Klicken*, beim Schreiben *Befehle*. | die meisten; zwei Tasterbewegungen wählen zwei Ebenen |
| **Nur Tippen** | Alles läuft von selbst, jedes Drücken nimmt, was leuchtet. Halten hat keine Bedeutung. | wer nicht kontrolliert halten oder loslassen kann |

**Feld 0:** Das erste Feld der obersten Ebene leuchtet nur so lange, wie ein kurzes Tippen dauern darf
(Einstellung „Kurz tippen“, Standard 0,6 s). Es gibt dadurch keine eigene Tipp-Erkennung – auch das Tippen folgt der
einen Regel.

**Ende einer Ebene:** Ein gehaltener Durchlauf läuft einmal; danach bleibt die Markierung auf dem Schlussfeld stehen
(ganz oben „✕ schließen“, sonst „↩ zurück“) und Loslassen geht nur eine Ebene zurück. Eine von selbst laufende Ebene
läuft zwei Runden und schließt dann ohne Aktion. Ein verlorenes Loslassen (Taster meldet zweimal „gedrückt“) startet
die Ebene neu, statt etwas auszuwählen.

**Wiederholbare Befehle** (Löschen, Pfeile) lösen sofort einmal aus und wiederholen, solange gehalten wird (begrenzt
auf 10 s bzw. 25×); danach bleibt die Markierung auf dem Befehl stehen – einfach noch einmal drücken.

**Filter für beide Bedienarten:** Entprellung · Mindestdruckdauer (mit echtem Zeitstempel) · Wiederholsperre gegen
Nachzucken (beim Morsen höchstens 60 ms, sonst gingen schnelle Punkte verloren) · **Wackler beim Halten** (Standard
60 ms: öffnet der Kontakt beim Halten kurz – Zittern, alter Taster –, ist das noch kein Loslassen) ·
Reaktionsausgleich (Standard 30 ms – gleicht nur die Anzeige aus: **genommen wird, was beim Drücken zu sehen ist**; wer oft knapp zu spät drückt, kann ihn erhöhen; höchstens 40 % eines Schritts, nur für Menüfelder – die Linie bleibt dort stehen, wo sie beim Drücken zu sehen war).
Der Zeitstempel stammt direkt aus dem Tastatur-/Maus-Hook. Steckt ein Druck noch im Filter, laufen Abläufe mit
Zeitgrenze (Pause bis zum Buchstaben, Ende einer Liste, Ende der Linie) nur bis zu seinem Beginn weiter – ein Druck
kurz vor der Grenze zählt also noch.

**Listen laufen von selbst:** Alles unter „Mehr …“ – auch die Listen der Fenster und Programme – läuft ohne Halten.
Wird ein solches Feld mit gedrücktem Taster gewählt, wartet die Liste, bis der Taster losgelassen ist. Lange Listen
gedrückt zu durchlaufen war im Praxistest anstrengend und fehleranfällig. Schlägt das Aufbauen einer Liste fehl,
schließt sich das Menü, statt hängen zu bleiben.

**Ausblenden:** Mouse Scan lässt sich ganz ausblenden (Film, Präsentation, Spiel) – Leiste und Linien verschwinden,
der reservierte Platz wird frei. In „Halten & Loslassen“ gehört Halten zur Bedienung; die Geste zählt deshalb erst,
wenn der Durchlauf der obersten Ebene zu Ende ist und die Markierung auf „✕“ steht: von da an noch 3 s weiter halten
(ein Balken zeigt den Fortschritt). In „Nur Tippen“: aus dem Ruhezustand 3 s halten. Schneller geht es über
„Mehr … → Ausblenden“. **Ein Druck** auf den Taster blendet wieder ein; dieser Druck löst sonst nichts aus.
Normales Schreiben, Scrollen oder Löschen blendet nicht aus. Die Zeit ist einstellbar, die Geste abschaltbar.

**Vollbild:** Deckt ein fremdes Fenster den ganzen Bildschirm (Film, Präsentation, Spiel), blendet sich Mouse Scan
einmal von selbst aus und kommt von selbst zurück, wenn das Vollbild endet. Wer es im Vollbild per Taster
zurückholt, behält es. Abschaltbar.

Einen **Hilferuf** (Alarm nach sehr langem Halten) gab es in früheren Versionen. Er löste im Alltag vor allem
Fehlalarme aus – etwa wenn ein Menü hing – und wurde gestrichen.

---

## 4. Klicken (Linien-Scan mit Ziel-Magnet)

Der Linien-Scan ist der Hauptweg: Er sieht auf jeder Webseite und in jedem Programm gleich aus und hängt nicht davon
ab, wie gut ein Programm seine Bedienflächen meldet. (Der frühere Element-Scan mit Gruppen war je nach Seite
unterschiedlich lang und unzuverlässig; er wurde entfernt.)

1. **Kurz tippen** – eine senkrechte Linie läuft nach rechts (nach kurzer Startpause; hin und zurück, kein Sprung).
2. **Drücken** hält sie genau dort an, wo sie zu sehen ist – es wird nichts zurückgerechnet (ein Sprung der Linie
   war im Praxistest irritierender als die eigene Reaktionszeit). War sie schon zu weit: Taster gedrückt halten –
   nach einer halben Sekunde läuft sie langsam dorthin zurück, wo sie herkam; Loslassen übernimmt.
   Sehr langes Halten bricht ab („Loslassen bricht jetzt ab“).
3. Eine waagerechte Linie läuft nach unten. **Drücken** hält auch sie an; Halten lässt sie genauso zurücklaufen.
   Das Zielen ist damit an beiden Linien gleich – eine Geste, eine Bedeutung.

Was danach geschieht, ist einstellbar (**Klickart wählen**):

**Nach dem Zielen (Standard).** Nach dem Loslassen **steht das Ziel**: beide Linien stehen, der Mauszeiger bleibt am
Punkt, der Taster ist frei. Der nächste Druck entscheidet, wie geklickt wird: **kurz** = Linksklick. Wer **gedrückt
hält**, sieht *Linksklick · Rechtsklick · Doppelklick · Ziehen · Zeigen* laufen – in der Leiste und als Schild direkt
am Ziel, damit der Blick dort bleiben kann – und lässt los, wenn das Richtige leuchtet. Das ist dieselbe Regel wie
überall (Halten lässt laufen, Loslassen nimmt). „Linksklick“ bleibt eine volle Feldlänge stehen: kurzes Tippen und
ruhiges Loslassen bedeuten dasselbe. Am Ende steht „✕ nicht klicken“. „Ziehen“ nimmt die Stelle als Start und lässt
die Linien noch einmal für das Ziel laufen. Drückt niemand mehr, wird nicht geklickt; nach 20 s ist der Ruhezustand
erreicht (der Zeiger bleibt stehen). Bei „Nur Tippen“ läuft die Auswahl am Ziel sofort von selbst, Drücken nimmt –
geklickt wird, sobald der Taster wieder frei ist.

Ein erster Entwurf öffnete die Auswahl schon beim Halten *an der zweiten Linie*. Das hat sich im Praxistest nicht
bewährt: Halten ist dort bereits die Feineinstellung, und eine Geste mit zwei Bedeutungen je nach Linie war nicht zu
vermitteln. Deshalb sind Zielen und Wählen jetzt zwei getrennte Drücke. Der Preis ist ein Druck mehr je Klick; dafür
sieht man vor dem Klick, was der Zeiger am Ziel auslöst (Hover).

**Vorher.** Die Klickart kommt aus dem Menü (Doppelklick, Rechtsklick, Ziehen); nach der zweiten Linie wird sofort
geklickt. Ein Druck weniger je Klick – gut für alle, die fast nur links klicken.

**Hover:** Während die zweite Linie läuft, folgt ihr der echte Mauszeiger (am Ziel-Magneten: auf die umrahmte
Bedienfläche). Webseiten und Programme reagieren darauf wie auf eine Maus: Vorschaubilder, aufklappende Menüs, die
Bedienleiste eines Videos. Solche Inhalte sind sonst nur mit Mausbewegung erreichbar – eine Barriere, die damit
entfällt. „Zeigen“ lässt den Zeiger am Ziel stehen, ohne zu klicken. Abschaltbar.

Die Linien liegen **über allem** – auch über der eigenen Leiste und der Taskleiste. So ist die Linie die ganze Zeit
zu sehen, und der Moment zum Drücken lässt sich besser abpassen.

**Ziel-Magnet:** Während die Linien laufen, liest Mouse Scan im Hintergrund per UI Automation die Knöpfe, Links und
Eingabefelder des aktiven Fensters. Liegt eines davon höchstens 28 px neben dem Fadenkreuz, wird es grün eingerahmt
und beim Drücken sicher getroffen. Große Flächen (ganze Seiten, Listen) ziehen nicht an. Meldet ein Programm nichts,
wird einfach der gewählte Punkt geklickt – der Magnet ist eine Hilfe, keine Voraussetzung.

**Menü (Taster halten, loslassen nimmt), Standard:** Klicken · Scrollen · Schreiben · Seite zurück · Doppelklick ·
Rechtsklick · Mehr … – **Mehr (läuft von selbst, Drücken nimmt):** Ziehen · Fenster wechseln · Programme · Esc ·
Fenster schließen · Ausblenden · Töne an/aus (Töne sind anfangs aus) · Einrichten.

**Eigene Menüs:** Hauptauswahl, „Mehr …“ und Klick-Auswahl stehen als Listen in den Einstellungen. Jede Person kann
die Reihenfolge ändern, Einträge herausnehmen und neue aus einem Katalog aufnehmen (`MenuCatalog`: jeder Eintrag mit
Beschreibung in einfachen Worten – Seite vor, Neu laden, Tabs, Vollbild, Wiedergabe, Lauter/Leiser, Größer/Kleiner,
Enter, Kopieren/Einfügen, Mittelklick …). Fest sind nur „Klicken“ vorn, „Mehr …“ am Ende und „Linksklick“ vorn in der
Klick-Auswahl – kurz tippen bedeutet immer dasselbe. „Einrichten“ lässt sich verschieben, aber nie entfernen; eine
beschädigte Einstellung wird beim Laden repariert. Einträge wie Lauter oder Größer bleiben nach dem Auslösen
markiert (noch einmal drücken oder halten stellt weiter).

**Tempo je Bereich:** Ein gemeinsames Grundtempo (Scan-Takt) und dazu ein Faktor je Bereich – Hauptauswahl,
Klick-Auswahl, Listen, Tastatur-Zeilen, Tasten, Buchstaben; die Linien haben ihre eigene Durchlaufzeit. Eingestellt
wird nicht über Zahlen, sondern über das Erleben: Eine Vorschau läuft im aktuellen Tempo, „Schneller“/„Langsamer“
ändern es stufenweise, „Passt so“ übernimmt. Der frühere Reaktionstest ist entfallen – wie schnell jemand auf ein
aufleuchtendes Feld drückt, sagt wenig darüber, welches Tempo sich beim Auswählen in einem Menü oder beim Abpassen
einer Linie gut anfühlt, und es ist je Bereich verschieden.

- **Doppelklick/Rechtsklick/Ziehen** starten den Linien-Scan und gelten nur für den nächsten Klick.
- **Nach einem Klick in ein Eingabefeld** öffnet sich die Wortampel von selbst – aber nur, wenn der Klickpunkt
  wirklich im Feld liegt. Dass irgendwo ein Eingabefeld den Fokus hat (etwa die Adresszeile nach einem Klick auf
  einen Tab), reicht nicht. Weil Webseiten Suchfelder oft erst beim Anklicken fertig aufbauen, wird bis zu dreimal
  nachgesehen.
- **Nach Enter** (z. B. Suche abschicken) geht es von selbst zurück zum Klicken, wenn kein Eingabefeld mehr aktiv ist.

**Scroll-Modus.** Scrollen braucht zwei Angaben: *wo* und *wohin*. Beides in ein Menü zu packen („Runter“ und
„Hoch“ neben „Klicken“) war im Praxistest unklar. Deshalb ist Scrollen ein eigener Modus mit derselben Regel wie
überall:

- Beim Öffnen wählt Mouse Scan die Scroll-Stelle selbst – die Mitte des aktiven Fensters, dort liegt fast immer der
  Inhalt – und markiert sie mit ⇕.
- **Kurz tippen = ein Stück runter** (Standard: etwa eine halbe Bildschirmseite, gleitend). Lesen heißt: tippen,
  lesen, tippen.
- **Halten:** Runter · Hoch · Klicken · Andere Stelle. „Klicken“ führt zurück in den Klick-Modus; „Andere Stelle“
  wählt mit den beiden Linien einen anderen Bereich (z. B. eine Liste am Rand) – dabei wird nicht geklickt.
- In „Nur Tippen“ bleibt die Markierung nach einem Schritt auf Runter/Hoch stehen: weiterdrücken scrollt weiter.

**Startmenü und Alt+Tab** würden die Overlays verdecken. Deshalb bringt Mouse Scan eigene Listen mit:
**Programme** (aus den Startmenü-Verknüpfungen, häufig benutzte zuerst) und **Fenster wechseln**. Beide Listen
laufen von selbst. Die Programmliste wird im Hintergrund gelesen; Ordner ohne Zugriffsrecht werden übersprungen.

---

## 5. Schreiben (Wortampel · QWERTZ · Morse)

Drei Tastaturarten, wählbar in den Einstellungen und in der Einrichtung per Taster. Befehle, Wortvorhersage,
Großschreibung und Mitschreibzeile sind bei allen dieselben.

### Wortampel (Standard)

Oberste Ebene (feste Reihenfolge): **Befehle (Feld 0) · Wörter ✎ · Grün ● · Gelb ▲ · Rot ■ · Grün ◆ · ✕**

| Zeile | Tasten |
|---|---|
| Grün ● | 1 abc · 2 def |
| Gelb ▲ | 3 ghi · 4 jkl · 5 mno |
| Rot ■ | 6 pqrs · 7 tuv · 8 wxyz |
| Grün ◆ | 9 äöüß · . , ? ! |

Ein Buchstabe in „Halten & Loslassen“: **halten** bis die Farbe leuchtet – **loslassen** – die Tasten laufen –
**drücken** auf der Taste – gehalten laufen ihre Buchstaben – **loslassen** schreibt. Kurz getippt schreibt eine
Taste ihren ersten Buchstaben. Wer bei den Buchstaben zu lange hält, landet auf „↩ zurück“ und ist wieder bei den
Tasten der Zeile, nicht am Anfang.

**Buchstaben laufen schneller:** Zeilen und Tasten wollen gelesen und gefunden werden; in der Buchstabenebene stehen
nur noch drei, vier bekannte Zeichen. Ein Buchstabe bleibt deshalb nur 65 % des Scan-Takts markiert (einstellbar,
30–100 %).

Eigene Layouts als JSON. (Ein Layout „nach Häufigkeit“ gab es früher – ohne gewohnte Reihenfolge war es nicht
schneller, sondern nur schwerer zu finden; es ist entfallen.)

**Nach Löschen wieder vorn:** Wie nach jedem Buchstaben und nach dem Leerzeichen geht es nach „Löschen“ wieder am
Anfang los. Beim Halten wiederholt sich das Löschen weiterhin. (In Untermenüs wie „Mehr“ bleibt die Markierung stehen.)

### QWERTZ

Das volle deutsche Layout, gezeichnet wie die Computertastatur – jede Taste so breit wie dort (⌫, ⏎, ⇧, Leertaste),
die Reihen eingerückt und bündig:

| Reihe | Tasten |
|---|---|
| Zahlen | 1 2 3 4 5 6 7 8 9 0 ß ⌫ (mit ⇧: ! " § $ % & / ( ) = ?) |
| Q | q w e r t z u i o p ü + ⏎ |
| A | a s d f g h j k l ö ä # |
| Y | ⇧ < y x c v b n m , . - (mit ⇧: > ; : _) |
| Leertaste | #+= ◀ Leerzeichen ▶ |

Gescannt wird nur die Tastatur: erst die Reihe, dann die einzelne Taste. **⇧** schaltet um: einmal groß → dauerhaft
groß (⇪, die Taste ist eingefärbt) → klein; die Tasten zeigen immer, was sie gerade schreiben. **#+=** öffnet die
Zeichenebene (@ € # & + * = / \ | ~ ( ) [ ] { } < > ^ ° % „ “ – … § $ £ ² ³ µ); nach einem Zeichen geht es von selbst
zurück zu den Buchstaben – wie bei Handytastaturen. Gewohnt, aber mit 11–13 Tasten je Reihe deutlich mehr Schritte
als die Wortampel. Ohne Ampelfarben: die Reihen tragen eigene Farben (farbenblind-sicher auf Wunsch).

### Morse

Kein Scan beim Schreiben – der Taster selbst gibt den Code ein:

- **kurz** (unter „kurz tippen“) = Punkt ·, **länger** = Strich −; schon beim Halten zeigt die Leiste, was es wird
- **Pause** (Standard 1,2 s) schreibt den Buchstaben; ein Code, den es nicht gibt, wird verworfen (Ton „Abbruch“)
- **lange halten** (Standard 1,6 s) ohne angefangenen Buchstaben: es laufen **zuerst die drei Wortvorschläge**,
  danach die Befehle (Leerzeichen · Löschen · Enter · Groß · Zahlen · Zeichen · Klicken · Mehr) – Loslassen nimmt.
  Sofort loslassen nimmt also den ersten Vorschlag; rechts in der Leiste stehen sie nummeriert ①②③
- **sehr lange halten mitten in einem Buchstaben** verwirft ihn („verworfen – neu anfangen“) – die schnellste
  Korrektur, ohne Befehlsliste. Die Grenze liegt bei mindestens dem Vierfachen der Strich-Grenze (Standard 2,4 s),
  damit ein absichtlich langer Strich nichts verwirft. Die Leiste kündigt es beim Halten an („weiter halten:
  Buchstaben verwerfen“)
- **Morse-Tempo** (Voreinstellungen): gemütlich · normal · zügig · schnell · sehr schnell · eigenes. „normal“ nimmt
  „kurz tippen“ als Grenze Punkt/Strich; die schnellen Stufen haben eigene, kurze Zeiten (sehr schnell: Strich ab
  170 ms, Pause 350 ms, Halten 800 ms). Unter „eigenes“ gelten Grenze, Pause und Halten einzeln. Ein Punkt bleibt
  immer möglich: Die Grenze liegt mindestens 100 ms über der Mindestdruckdauer
- **Wortpause** (Standard aus): wer möchte, lässt nach einem Buchstaben und einer längeren Ruhe von selbst ein
  Leerzeichen folgen – wie die Pause zwischen Wörtern beim Funken. Bewusst aus, weil ein Nachdenken mitten im Wort
  sonst ungewollt ein Leerzeichen setzt
- **Irrung:** sechs oder mehr Punkte (······) löschen das letzte Zeichen – wie beim Funken
- **Autokorrektur** (abschaltbar): Am Wortende (Leerzeichen, Satzzeichen, Enter) wird ein unbekanntes Wort durch das
  wahrscheinlich gemeinte ersetzt. Gemessen wird im Morsecode, nicht in Buchstaben: ein zerfallenes „a“ (·− → e t),
  ein Punkt zu viel oder zu wenig kosten wenig, ein ganz anderer Buchstabe viel; häufige Wörter gewinnen bei
  Gleichstand. Kurze Wörter werden nur bei sehr kleinem Abstand korrigiert, Namen und Unbekanntes bleiben sonst stehen.
  Die Leiste zeigt „korrigiert: hetllo → hallo“, und **Löschen direkt danach nimmt die Korrektur zurück** (das Wort
  wird dann gelernt)
- **Sonderzeichen:** Ziffern und Satzzeichen nach dem internationalen Morsealphabet (. , ? ! - : ; / @ ( ) + = " ');
  alles Weitere über „Zeichen“ in den Befehlen
- ITU-Alphabet, dazu ä ·−·−, ö −−−·, ü ··−−, ß ···−−··, ch −−−−

**Darstellung im Stil des Morse-Spielzeugs:** Baum mit der Wurzel oben („Antenne“), jede Ebene ein Zeichen mehr,
links Punkt, rechts Strich, vier Ebenen (alle Buchstaben). Kreise = Punkt, Kästen = Strich. Der eingegebene Weg leuchtet
wie die Lämpchen (Punkt grün, Strich rot), der erreichte Knoten ist markiert, die zwei nächsten Möglichkeiten bleiben
deutlich, der Rest tritt zurück. Links groß der Buchstabe, der gerade entsteht, mit Balken für die Pause; rechts die
Wortvorschläge bzw. ab der dritten Stelle, was über den Baum hinaus noch kommt (Ziffern, Satzzeichen).

**Befehle (Feld 0, kurz tippen):** Leerzeichen · Löschen · Enter · Groß · Zahlen · Zeichen · Klicken · Mehr … –
**Mehr:** ◀ · ▶ · Wort löschen · Rückgängig · Tab · Ausblenden. Zahlen und Zeichen bleiben für mehrere
Eingaben offen.

**Wortvorhersage:** Die Zeile „Wörter“ steht direkt nach den Befehlen – ein Vorschlag spart meist mehrere
Buchstaben, deshalb lohnt der eine Takt, den die Farbzeilen dadurch später kommen.

- **Ergänzen:** zum angefangenen Wort die passenden Wörter (Grundwortschatz mit rund 2.500 Wörtern der Alltagssprache,
  dazu häufige gebeugte Formen). Wörter, die in typischen Wendungen vorkommen, werden bevorzugt.
- **Vertipper verziehen:** Findet sich zu den getippten Buchstaben nichts, kommen Wörter, die bis auf einen Buchstaben
  passen („hsus“ → „Haus“) – nur dann, damit echte Treffer nicht verdrängt werden.
- **Nächstes Wort:** nach einem Wort das, was meist folgt („guten“ → „Morgen“, „ich“ → „möchte · habe · bin“), am
  Satzanfang typische Anfänge. Grundlage ist eine Liste häufiger Wendungen (`wendungen-de.txt`).
- **Lernt mit:** eigene Wörter und Wortfolgen steigen mit jeder Verwendung; neue Wörter erscheinen erst nach
  **zweimaliger** Verwendung (Tippfehler-Schutz). Alles bleibt lokal in `woerter.json`.
- Ein Vorschlag schreibt das Wort samt Leerzeichen; ein Satzzeichen danach rückt von selbst ans Wort.
- **In Passwortfeldern weder Vorschläge noch Lernen.**

**Sichtbarkeit:** Leiste als AppBar (Platz reserviert; maximierte Fenster rücken darüber) · liegt das Feld eines
nicht maximierten Fensters hinter der Tastatur, wird das Fenster nach oben geschoben und beim Verlassen zurückgesetzt ·
**Mitschreibzeile** zeigt den Text des fokussierten Feldes (per UIA) · blauer Rahmen um das aktive Eingabefeld ·
in der Tasten-/Buchstabenebene wächst die aktive Zeile.

**Effizienz:** Beim Öffnen der Tastatur wird der vorhandene Feldtext gelesen: Satzanfang und angefangenes Wort
stimmen auch nach einem Ausflug in den Klick-Modus. In „Nur Tippen“ geht es nach jedem Buchstaben direkt bei den
Farben weiter.

---

## 6. Gestaltung

- Ruhige, dunkle (oder helle) Flächen, farbiger Akzentstreifen statt Vollfarbe, keine Leuchteffekte.
- **Markierung:** weiße Fläche, schwarze Schrift, schwarz-weißer Doppelrahmen – auf jeder Zeilenfarbe sichtbar.
- **Ablaufbalken** am markierten Element zeigt, wann es weiterspringt (Timing-Hilfe).
- Paletten: *Klassisch* (Grün/Gelb/Rot/Grün) oder *Farbenblind-sicher* (Okabe-Ito: Blaugrün/Gelb/Orange/Blau).
- Tastenbeschriftung fest in Großbuchstaben; ⇧-Hinweis zeigt, ob groß geschrieben wird.
- Kein Blinken (Anfallsrisiko); Hinweise erscheinen ruhig in der Leiste.

---

## 7. Eingänge & Integration

- **Taster**: jede Taste (USB-Interfaces), Maustaste (nicht links), Gamepad/**Xbox Adaptive Controller** (XInput).
- **Software-Schalter**: EyeCommander (Blinzeln), Kamera-/Sprachschalter – simulierte Tasten werden akzeptiert.
- **Lokale Schnittstelle** (Named Pipe `MouseScan.Switch`, nur aktueller Benutzer):
  `MouseScan.exe --signal tap|down|up|pause|settings|setup|mouse|keyboard|sleep|quit` – für AutoHotkey, Stream Deck,
  Arduino (`sleep` blendet aus, `setup` öffnet die Einrichtung, `quit` beendet Mouse Scan sauber).
- Ausgabe über `SendInput` → funktioniert mit jeder Anwendung, auch Grid 3/OptiKey parallel.

---

## 8. Robustheit

- **Taster-Erfassung auf eigenem Thread** mit eigener Nachrichtenschleife: Hängt die Oberfläche, entfernt Windows
  die Hooks nicht (Hook-Timeout). Watchdog meldet sie alle 30 s neu an.
- **Admin-Fenster:** Windows lässt Apps ohne Sonderrechte solche Fenster nicht bedienen (UIPI). Mouse Scan erkennt das,
  warnt in der Leiste und holt nach 10 s das vorherige Fenster zurück – niemand bleibt ausgesperrt.
  Gamepad-Taster (XInput) funktionieren auch dann.
- **Kürzel für Assistierende** nur mit der *linken* Alt-Taste (AltGr+E = „€“ löst nichts aus).
- **Pause** endet automatisch; offene Einstellungen schließen sich nach 10 min ohne Eingabe.
- Eingangsfilter wertet gebündelt ankommende Flanken korrekt (kein verlorener Druck, wenn die Oberfläche kurz hängt).
- Nach Abbruch der Einstellungen gilt wieder der gespeicherte Taster; in offenen Dialogen löst der Taster keine Knöpfe aus.
- **Menüs der Taskleiste:** Die Leiste holt sich regelmäßig nach oben. Liegt dabei ein Menü oder Popup eines anderen
  Programms über ihr (ausgeblendete Symbole ^, Kontextmenüs im Infobereich), reiht sie sich direkt darunter ein, bis
  es wieder zu ist – die Linien bleiben darüber und sind durchklickbar. Der Ziel-Magnet kennt auch diese Menüs.
- Kernlogik automatisch getestet (129 Tests: Navigator, beide Bedienarten, Linien-Scan, Klickart vorher/nach dem Zielen, Hover,
  Scroll-Modus, Ziel-Magnet, eigene Menüs, QWERTZ mit ⇧ und Zeichenebene, Morse mit Wortpause, Irrung und
  Autokorrektur, Tempo je Bereich, Wortvorhersage, Ausblenden, Einrichtung und Einführung per Taster,
  Autostart-Regel, Einstellungs-Migration). Alte Einstellungsdateien werden übernommen – Taster und Tempo bleiben erhalten.
- Die oberste Ebene wird bei jedem Öffnen frisch aufgebaut – Anzeige, Ansage und Auswahl der Wortvorschläge
  stimmen immer überein.

## 9. Installation, Updates, Veröffentlichung

- **Ein Klick:** `MouseScan-win-Setup.exe` (Velopack) installiert ohne Adminrechte nach `%LOCALAPPDATA%\MouseScan`,
  legt Verknüpfungen an und startet. Eigenständig (.NET ist enthalten).
- **Einrichtung per Taster, erster Start – die Einführung:** zehn Seiten, jede mit einem bewegten Bild, das genau
  das vorführt, was die Seite erklärt (gezeichnet in WPF, keine Videodateien):
  ① Willkommen – Taster zweimal drücken (das zweite Drücken bestätigt – ein Zufallstreffer wird so nicht zum Taster).
  ② Die eine Regel (Markierung läuft, Drücken nimmt – „Verstanden“ ist schon die erste Übung). ③ Grundtempo.
  ④ Bedienart. ⑤ Klicken mit den zwei Linien – Klickart *nach dem Zielen* oder *vorher*. ⑥ Scrollen, Fenster,
  Programme. ⑦ Schreiben – Wortampel, QWERTZ oder Morse: das Bild ist die **echte Tastatur-Leiste** mit den eben
  gewählten Einstellungen, ein Pilot (`TypingPilot`) bedient sie wie ein Mensch und schreibt „hallo“ (er drückt und
  lässt los, sobald das Richtige leuchtet). Unter **Ausprobieren** (`KeyboardPractice`) bedient der eigene Taster die
  Tastatur: „hallo“ nacheinander mit Wortampel, QWERTZ und Morse – geschrieben wird nur in die Vorschau. Nach „hallo“
  geht es von selbst weiter, 20 s ohne Druck überspringen eine Tastatur; für Assistierende gibt es zwei Knöpfe.
  ⑧ Wortvorschläge an/aus. ⑨ Ausblenden und Hilfe. ⑩ Start mit Windows. Wenige Felder stehen als Kacheln
  nebeneinander, die Empfehlung vorn und mit „✓ eingestellt“ markiert; Punkte oben zeigen den Fortschritt, „Zurück“
  geht jederzeit. Die Auswahl läuft bewusst langsam von selbst (mindestens 2 s je Feld), Drücken nimmt, was leuchtet;
  Anklicken mit der Maus geht auch. Warnung, wenn eine normale Taste (Leertaste/Enter) als Taster eingelernt wird.
  Später lässt sich die Einführung in der Übersicht („Einführung“) noch einmal durchgehen.
- **Einrichtung per Taster, später** („Mehr … → Einrichten“): eine Übersicht – Tempo (je Bereich, mit Vorschau) ·
  Menüs (verschieben, herausnehmen, hinzufügen) · Bedienung · Klicken (Klickart, Hover, Ziel-Magnet) · Schreiben ·
  Einführung · Start mit Windows · Anderer Taster · Fertig · Abbrechen. Lange Listen werden in Seiten geteilt („Weitere …“); „Zurück“ steht
  auf jeder Seite. Nach „Schneller“ oder „Nach vorn“ bleibt die Markierung auf dem Feld – noch einmal drücken stellt
  weiter. Gespeichert wird erst mit „Fertig“.
- **Autostart:** Eintrag im „Run“-Schlüssel des Benutzers (keine Adminrechte), gesetzt in der Einrichtung oder den
  Einstellungen, entfernt bei der Deinstallation. Beim Start wird er abgeglichen: Die installierte Version übernimmt
  ihn von einer anderen Kopie, eine Entwicklungs- oder USB-Kopie nimmt ihn der Installation nicht weg, ein Eintrag
  auf eine gelöschte Kopie wird repariert. Der Pfad bleibt über Updates hinweg gleich.
- **Veröffentlichen:** Tag `v1.2.3` auf `main` pushen → GitHub Actions prüft (Version, Stand liegt auf `main`), testet,
  packt (`vpk`) und veröffentlicht das Release mit Installer, portabler ZIP und Update-Feed. Jeder Pull Request baut
  den Installer zur Probe mit.
- **Auto-Update:** Installierte Versionen suchen kurz nach dem Start und danach alle sechs Stunden, laden im
  Hintergrund (meist nur ein kleines Delta) und installieren **beim nächsten Programmstart** – also in der Regel beim
  nächsten Einschalten des PCs, nie mitten in der Bedienung. Wird Mouse Scan über das Menü beendet, installiert es
  das Update still und bleibt beendet. Assistierende können es über das Symbol im Infobereich sofort einspielen.
  Signale (`--signal …`) und ein zweiter Programmstart lösen bewusst keine Installation aus – sonst würde ein über
  die Schnittstelle angebundener Taster das laufende Mouse Scan beenden.
- **Update-Quelle:** das GitHub-Repository des Builds; alternativ ein Ordner/Netzlaufwerk oder eine Web-Adresse mit
  dem Update-Feed (Einrichtungen ohne GitHub-Zugang, lokale Tests).
- Einstellungen/Wörter in `%APPDATA%\MouseScan` (überleben Updates und Neuinstallation).

### Mac-Fassung

Eigene App (`src/MouseScan.Mac`, Avalonia) über demselben Kern – Bedienung, Einrichtung, Tastaturen und Einstellungen
sind gleich, nur der Systemzugriff ist neu (`src/MouseScan.Mac.Native`, direkte Aufrufe ohne Zusatzpakete):

| Aufgabe | Windows | macOS |
|---|---|---|
| Taster abfangen | Low-Level-Hooks | CGEvent-Tap (Recht „Eingabeüberwachung“) |
| Klicken, Tippen, Scrollen | SendInput | CGEvent (Recht „Bedienungshilfen“); Medientasten über NSEvent |
| Ziel-Magnet, Eingabefeld erkennen | UI Automation | Accessibility-API (AXUIElement); Chrome/Electron mit `AXManualAccessibility` |
| Leiste | AppBar (reserviert Platz) | schwebendes Fenster über Dock-Ebene auf allen Spaces – kein Platz reserviert |
| Programme / Fenster | Startmenü-Verknüpfungen, Fensterliste | Programme-Ordner (Finder-Namen), laufende Programme |
| Autostart | Registry `Run` | LaunchAgent im Benutzerordner |
| Töne, Sprache | System.Speech | erzeugte WAV über `afplay`, Stimmen über `say` |
| Installer, Updates | Velopack Setup.exe | Velopack .pkg je Prozessor (`osx-arm64`, `osx-x64`), eigener Update-Kanal |

Einstellungen liegen unter `~/Library/Application Support/MouseScan`. Kürzel auf dem Mac: ⌃⌥P Pause, ⌃⌥S Einstellungen.

---

## 10. Bekannte Grenzen & Fahrplan

| Thema | Stand | Nächster Schritt |
|---|---|---|
| Startmenü, Suche, Admin-Fenster (UAC) liegen über/außerhalb normaler Apps | eigene Programm-/Fensterlisten als Ersatz | signierte Installation nach *Program Files* mit `uiAccess=true` (Code-Signatur nötig) |
| Sperrbildschirm, Strg+Alt+Entf | für keine App bedienbar | Windows-Anmeldung per Hello/Autologin mit Assistierenden abwägen |
| Mehrere Monitore | nur Hauptbildschirm | Linien-Scan je Monitor |
| Dicht gepackte Links (Listen, Menüs) | Ziel-Magnet nimmt das nächstgelegene Ziel im Umkreis von 28 px | optionale Lupe für die zweite Linie |
| Timing-Einstellung | Grundtempo (Presets) + **Tempo je Bereich** mit laufender Vorschau | aus dem Gebrauch lernen (häufiges Danebengreifen → langsamer anbieten) |
| Ein Druck mehr je Klick (Klickart „nach dem Zielen“) | umstellbar auf „vorher“ | aus dem Gebrauch lernen: wer fast nur links klickt, bekommt „vorher“ angeboten |
| Eigene Menüeinträge | Auswahl aus festem Katalog | frei belegbare Tastenkombinationen und Programme |
| Wortvorhersage | Präfix-basiert | Folgewort-Vorhersage, Satzbausteine |
| Sprachausgabe | liest Elemente vor | Takt wartet auf Ende der Ansage |
| Profile | eine Einstellung | Export/Import, mehrere Profile (z. B. Tagesform) |
| Code-Signatur | keine (SmartScreen-Warnung) | Azure Trusted Signing in `release.yml` aktivieren |
| Mac: Beglaubigung | ad hoc signiert – Gatekeeper-Hinweis, Erlaubnisse nach Updates evtl. neu | gleichbleibendes Zertifikat (Secrets `MAC_SIGN_P12`), später Apple-Developer-ID + Notarisierung |
| Mac: Erprobung | nur auf GitHub-Runnern gebaut, noch nicht im Alltag getestet | Test auf echten Macs (Apple Silicon und Intel), Rückmeldungen sammeln |
| Mac: Gamepad, Platz für die Leiste | fehlen | GameController-Framework; Dock-Hinweis in der Einrichtung |
