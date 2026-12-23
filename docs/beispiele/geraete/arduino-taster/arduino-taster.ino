/*
  Mouse Scan – Eigenbau-Eingabegerät mit Arduino (Uno, Nano, Leonardo, ESP32 …)

  Zwei Taster (3,5-mm-Klinkenbuchsen) an Pin 2 und 3 gegen GND, ein Drucksensor oder
  Potentiometer an A0. Das Gerät schickt einfache Textzeilen über USB (seriell):

    links down / links up      → in Mouse Scan: ext:links
    rechts down / rechts up    → ext:rechts
    druck 0.42                 → ext:druck (0 … 1, z. B. für zwei Stufen: leicht = Weiter, fest = Taster)

  In Mouse Scan: Einstellungen → Geräte → „Serielle Geräte“ den Anschluss eintragen (z. B. COM3),
  speichern, dann „Neuen Eingang einlernen …“ und am Gerät drücken.
*/

const int PIN_LINKS = 2;
const int PIN_RECHTS = 3;
const int PIN_DRUCK = A0;
const unsigned long ENTPRELLEN_MS = 15;   // Mouse Scan filtert zusätzlich – hier nur grob

struct Taster {
  const char* name;
  int pin;
  bool zustand;
  unsigned long seit;
};

Taster taster[] = {
  { "links", PIN_LINKS, false, 0 },
  { "rechts", PIN_RECHTS, false, 0 },
};

float letzterDruck = -1;
unsigned long letzteDruckMeldung = 0;

void setup() {
  Serial.begin(115200);
  for (auto& t : taster) pinMode(t.pin, INPUT_PULLUP);
  Serial.println("# Mouse Scan Eigenbau-Geraet bereit");
}

void loop() {
  unsigned long jetzt = millis();

  for (auto& t : taster) {
    bool gedrueckt = digitalRead(t.pin) == LOW;   // gegen GND = gedrückt
    if (gedrueckt != t.zustand && jetzt - t.seit >= ENTPRELLEN_MS) {
      t.zustand = gedrueckt;
      t.seit = jetzt;
      Serial.print(t.name);
      Serial.println(gedrueckt ? " down" : " up");
    }
  }

  // Analogwert nur bei spürbarer Änderung melden, höchstens 50-mal pro Sekunde
  float druck = analogRead(PIN_DRUCK) / 1023.0;
  if (fabs(druck - letzterDruck) >= 0.02 && jetzt - letzteDruckMeldung >= 20) {
    letzterDruck = druck;
    letzteDruckMeldung = jetzt;
    Serial.print("druck ");
    Serial.println(druck, 3);
  }
}
