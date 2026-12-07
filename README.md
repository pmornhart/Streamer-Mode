# Streamer Mode

Schwärzt automatisch Telefonnummern, Adressen, E-Mails, Passwörter, API-Schlüssel, Stream-Keys
und eigene Begriffe auf dem Bildschirm, sobald der Modus aktiv ist, und unterdrückt solange die
Windows-Benachrichtigungen.

## Starten

1. `dist/StreamerMode.zip` auf den Windows-PC kopieren und entpacken.
2. `StreamerMode.exe` doppelklicken. Eine Installation ist nicht nötig.
   Windows SmartScreen meldet beim ersten Start evtl. „Unbekannter Herausgeber“:
   „Weitere Informationen“ → „Trotzdem ausführen“.
3. Das Symbol erscheint unten rechts im Infobereich (grau = inaktiv, rot = aktiv).

Voraussetzung: Windows 10 (1809+) oder Windows 11, Sprachpaket mit Texterkennung
(bei deutschem oder englischem Windows normalerweise schon dabei).

## Modi

| Modus | Verhalten |
|---|---|
| **An** | Immer aktiv |
| **Automatisch** | Aktiv, solange ein Auslöser zutrifft |
| **Aus** | Nie aktiv |

Tastenkürzel **Strg+Alt+S** schaltet sofort an/aus (änderbar).

## Auslöser (Modus „Automatisch“)

- **Programme:** Sobald z. B. Outlook (`outlook`, neues Outlook: `olk`), Thunderbird oder ein
  Passwortmanager läuft. Die Liste ist frei änderbar (Programmname aus dem Task-Manager → „Details“, ohne `.exe`).
- **OBS:** In OBS unter *Werkzeuge → WebSocket-Servereinstellungen* den Server aktivieren und
  Port/Passwort in Streamer Mode eintragen. Wahlweise aktiv, solange OBS streamt, aufnimmt oder überhaupt offen ist.

## Was erkannt wird

E-Mail-Adressen · Telefonnummern (DE/international/US) · IBAN · Kreditkarten (mit Prüfziffer) ·
IP-Adressen · Straße + Hausnummer · PLZ + Ort · API-Schlüssel und Tokens (OpenAI/Anthropic, GitHub, AWS,
Google, Slack, Discord, JWT) · **Twitch- und YouTube-Stream-Keys** · lange zufällige Zeichenketten ·
Werte hinter „Passwort:“, „PIN:“, „Telefon:“, „Adresse:“ … · **eigene Begriffe** (dein Name, deine Adresse …).

## Wichtig für OBS

- In OBS **„Bildschirmaufnahme“ (Display Capture)** verwenden. Nur dort landen die Balken im Stream.
  „Fensteraufnahme“ und „Spielaufnahme“ nehmen das Programmfenster direkt ab, *ohne* das darüberliegende Overlay.
- Vor dem ersten echten Stream eine **Testaufnahme** machen und prüfen, ob alles abgedeckt wird.

## Wie es funktioniert

1. Alle ~0,6 s wird jeder Monitor fotografiert und mit der eingebauten Windows-Texterkennung gelesen
   (alles lokal, nichts wird hochgeladen; unveränderte Bildschirme werden übersprungen).
2. Die Texte laufen durch die Erkennungsregeln (`src/StreamerMode.Core/Detection`).
3. Über die gefundenen Stellen legt ein durchsichtiges, nicht anklickbares Fenster schwarze Balken.
   Die Balken bleiben 2,5 s stehen, damit nichts flackert.
4. Benachrichtigungen: Fokus-Assistent/„Nicht stören“ auf „Nur Alarme“ und App-Popups aus. Der vorherige
   Zustand wird gemerkt und beim Ausschalten (auch nach einem Absturz beim nächsten Start) zurückgestellt.

Einstellungen: `%AppData%\StreamerMode\settings.json` (das OBS-Passwort wird mit Windows-DPAPI verschlüsselt),
Protokoll: `%AppData%\StreamerMode\log.txt` (enthält keine erkannten Inhalte).

## Grenzen

- Texterkennung ist nicht perfekt: sehr kleine, schräge oder stark stilisierte Schrift kann durchrutschen.
  Bei Bedarf „Genauigkeit: Sehr hoch“ wählen.
- Zwischen dem Erscheinen eines Textes und dem Balken vergehen bis zu ~1 Sekunde (Scan-Intervall + Erkennung).
  Für heikle Fenster daher lieber vorher einschalten (Auslöser „Programm läuft“), nicht erst beim Öffnen.
- Exklusive Vollbild-Spiele überdecken das Overlay.
- Windows bietet keine offizielle Schnittstelle für „Nicht stören“. Die App nutzt dieselben Schalter wie
  die Einstellungen-App; je nach Windows-Version greift evtl. nur einer davon.

## Entwickeln

```bash
dotnet test tests/StreamerMode.Tests
```

```bash
dotnet publish src/StreamerMode.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o dist/StreamerMode
```

Aufbau: `StreamerMode.Core` (Erkennung, Auslöser-Logik, OBS-Client, plattformunabhängig und getestet) ·
`StreamerMode.App` (WPF: Overlay, Texterkennung, Benachrichtigungen, Tray, Einstellungsfenster) ·
`StreamerMode.Tests` (xUnit).
