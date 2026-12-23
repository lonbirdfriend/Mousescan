"""
Mouse Scan – Beispiel für eigene Geräte und Programme (Python 3, ohne Zusatzpakete).

Voraussetzung: In Mouse Scan unter Einstellungen → Geräte die „Netzwerk-Schnittstelle“ einschalten.
Danach meldet dieses Programm Signale, die in Mouse Scan wie jedes Gerät eingelernt und zugeordnet werden
(sie heißen dort ext:<name>, z. B. ext:kamera).

    python mousescan_client.py               # kleine Vorführung
    python mousescan_client.py tap           # einmal den Taster drücken
    python mousescan_client.py fuss down     # Signal „ext:fuss“ gedrückt

Eigene Erkennung (Kamera, Mikrofon, EMG, BCI …) einfach an MouseScan.signal(...) anschließen.
"""
import socket
import sys
import time


class MouseScan:
    """Verbindung zu Mouse Scan. Eine Zeile pro Nachricht – siehe docs/ERWEITERN.md."""

    def __init__(self, name="python", host="127.0.0.1", port=47811):
        self.sock = socket.create_connection((host, port), timeout=3)
        self.file = self.sock.makefile("r", encoding="utf-8")
        self._send(f"mousescan 1 {name}")          # Begrüßung – Pflicht als erste Zeile
        answer = self.file.readline().strip()
        if not answer.startswith("ok"):
            raise RuntimeError(f"Mouse Scan antwortet: {answer!r}")
        self.sock.settimeout(None)

    def _send(self, line):
        self.sock.sendall((line + "\n").encode("utf-8"))

    # Der Haupttaster
    def down(self): self._send("down")
    def up(self): self._send("up")
    def tap(self): self._send("tap")

    # Eigene Signale: gedrückt/losgelassen oder ein Wert von -1 bis 1 (für Stufen und Achsen)
    def signal(self, name, value):
        if value is True: value = "down"
        elif value is False: value = "up"
        elif isinstance(value, (int, float)): value = f"{max(-1.0, min(1.0, float(value))):.3f}"
        self._send(f"{name} {value}")

    # Aufgaben direkt auslösen: pause, settings, mouse, keyboard, sleep, wake, next
    def action(self, name): self._send(f"action {name}")

    def close(self):
        # Beim Trennen lässt Mouse Scan alles los, was dieses Programm gedrückt hielt.
        self.sock.close()


def demo(ms):
    print("Signal „ext:demo“: drei kurze Drücke …")
    for _ in range(3):
        ms.signal("demo", True); time.sleep(0.2)
        ms.signal("demo", False); time.sleep(0.6)
    print("Signal „ext:druck“: langsam von 0 auf 1 und zurück (für Stufen) …")
    for i in list(range(0, 21)) + list(range(20, -1, -1)):
        ms.signal("druck", i / 20); time.sleep(0.05)
    print("Fertig. In Mouse Scan unter Einstellungen → Geräte → Live-Anzeige sieht man beide Signale.")


if __name__ == "__main__":
    ms = MouseScan("beispiel")
    try:
        args = sys.argv[1:]
        if not args: demo(ms)
        elif args[0] in ("down", "up", "tap"): getattr(ms, args[0])()
        elif args[0] == "action": ms.action(args[1])
        else: ms.signal(args[0], args[1] if len(args) > 1 else True)
        time.sleep(0.1)
    finally:
        ms.close()
