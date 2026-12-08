<p align="center">
  <img src="assets/banner.png" alt="Streamer Mode" width="100%">
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?logo=windows&logoColor=white" alt="Windows 10 | 11">
  <img src="https://img.shields.io/badge/Version-1.6.0-E5383B" alt="Version 1.6.0">
  <img src="https://img.shields.io/badge/.NET-8-512BD4?logo=dotnet&logoColor=white" alt=".NET 8">
  <img src="https://img.shields.io/badge/OBS-28%2B-302E31?logo=obsstudio&logoColor=white" alt="OBS 28+">
  <img src="https://img.shields.io/badge/Lizenz-privat-555" alt="Lizenz privat">
</p>

<p align="center"><b>Ein Klick – und alles Private verschwindet aus deinem Stream.</b><br>
Telefonnummern, Adressen, E-Mails, Passwörter, Stream-Keys und alles, was du selbst einträgst.</p>

<p align="center">
  <img src="assets/screenshots/start.png" alt="Startseite mit Dashboard" width="49%">
  <img src="assets/screenshots/meine-daten.png" alt="Meine Daten" width="49%">
</p>
<p align="center">
  <img src="assets/screenshots/schwaerzung.png" alt="Schwärzung live auf Windows (ausgedachte Daten)" width="70%"><br>
  <sub>Echt auf Windows aufgenommen – Name, Nummer, E-Mail und Adresse sind abgedeckt (ausgedachte Daten).</sub>
</p>

---

## ✨ Was es kann

| | |
|---|---|
| 🪪 **Meine Daten** | Trag Name, Nummer, E-Mail, Adresse und Benutzernamen ein – das wird sofort abgedeckt, sogar schon beim Tippen, egal ob +49 oder 0170, und auch wenn die Texterkennung sich um einen Buchstaben vertut. |
| 📊 **Dashboard** | Auf einen Blick: wie oft heute abgedeckt wurde, was gefunden wurde, wie schnell und wie lange der Modus an war – nur Arten, nie Inhalte. |
| 🙈 **Du siehst alles, die Zuschauer nicht** | Über OBS, Meld Studio, Streamlabs oder XSplit werden die Balken nur ins Stream-Bild gelegt. Dein Bildschirm bleibt normal. |
| 🖥️ **Auch für Discord, Zoom & Co.** | Auf Wunsch schwärzt Streamer Mode direkt auf dem Bildschirm – das funktioniert mit jeder App. |
| ⚡ **Blitzschnell** | Schaut 20-mal pro Sekunde nach, liest nur geänderte Stellen und nutzt dafür mehrere Prozessorkerne gleichzeitig. |
| 🧩 **Apps mit Icons** | Wähle deine Apps aus einer Liste (Outlook, Thunderbird, Passwortmanager …). Ist eine offen, geht der Modus an. |
| 🌐 **Websites sperren** | Trag Seiten wie PayPal, Gmail oder dein Online-Banking ein – sie werden automatisch komplett abgedeckt. |
| 🎥 **Startet mit OBS, Meld & Co.** | Schaltet sich ein, sobald du mit OBS live gehst – oder sobald Meld Studio, Streamlabs, XSplit, Twitch Studio, PRISM oder vMix offen ist. |
| 🔕 **Keine Popups** | Windows-Benachrichtigungen sind stumm, solange der Modus an ist. Danach ist alles wie vorher. |
| 🛡️ **Durchblitz-Schutz** | Optional wird das Bildschirm-Bild in OBS minimal verzögert. Dann ist der Balken immer vor dem Text da. |
| 🔄 **Updates per Klick** | Die App findet neue Versionen selbst. |

**Erkennt automatisch:** E-Mail-Adressen · Telefonnummern · IBAN · Kreditkarten · IP-Adressen · Straße und Hausnummer ·
PLZ und Ort · Passwörter, API-Schlüssel und Tokens · Twitch- und YouTube-Stream-Keys · alles hinter „Passwort:“, „PIN:“,
„Telefon:“ … · **deine eigenen Daten** (Seite „Meine Daten“).

## 🚀 Installation

1. Unter [**Releases**](../../releases/latest) die Datei **`StreamerMode-Setup-….exe`** herunterladen und doppelklicken.
   Admin-Rechte braucht es nicht. Meldet Windows „Der Computer wurde durch Windows geschützt“: **Weitere Informationen → Trotzdem ausführen**.
2. Ohne Installation geht es auch: im selben Release **`StreamerMode.exe`** laden und starten.
3. Das Fenster öffnet sich, und Streamer Mode legt sich ins **Startmenü** und auf den **Desktop**. Unten rechts in der Taskleiste erscheint das Symbol: **grau = aus, farbig = an**.
   Fenster schließen = App läuft im Hintergrund weiter. Nochmal öffnen: Desktop-Symbol, Startmenü oder Klick aufs Taskleisten-Symbol.

> Voraussetzung: Windows 10 (ab 1809) oder 11. Die Texterkennung ist bei deutschem oder englischem Windows schon dabei.

## 🎮 Bedienung

**Start-Seite:** Großer Knopf zum sofortigen An- und Ausschalten. Darunter wählst du

- **Wann:** *Automatisch* (sobald eine deiner Apps/Websites offen ist oder OBS live geht) · *Immer an* · *Aus*
- **Wo:** *Nur im Stream* (OBS) · *Ganzer Bildschirm* (Discord, Zoom …) · *Beides*

**Tastenkürzel:** <kbd>Strg</kbd> + <kbd>Alt</kbd> + <kbd>S</kbd> schaltet sofort um (unter *Einstellungen* änderbar).

### Meld Studio (für „Nur im Stream“)

1. In Streamer Mode auf der Seite **Streaming** bei „Nur im Stream – mit Meld, Streamlabs, XSplit & Co.“ auf **Kopieren** klicken
   (Adresse `http://localhost:47920/`).
2. In Meld: **Ebene hinzufügen → Browser**, Adresse einfügen. Die Ebene **ganz nach oben** schieben und **so groß wie das ganze Bild** machen.
   Die Bildschirmaufnahme muss ebenfalls das ganze Bild füllen.
3. Auf der Startseite **„Nur im Stream“** wählen.

Streamer Mode verbindet sich außerdem von selbst mit Meld (Schnittstelle auf Port 13376) und schaltet sich ein, sobald du live gehst
oder aufnimmst. Ist die Masken-Ebene ausgeblendet, blendet er sie ein. Klappt die Verbindung nicht: in Meld unter
**Einstellungen → Erweitert** die Fernsteuerung erlauben.

**Streamlabs, XSplit, PRISM, Twitch Studio:** genauso mit einer **Browser-Quelle** und derselben Adresse. Ohne Browser-Ebene
schaltet sich Streamer Mode ein, sobald das Programm offen ist, und schwärzt auf dem Bildschirm.

### OBS einrichten (für „Nur im Stream“)

1. In OBS: **Werkzeuge → WebSocket-Servereinstellungen → WebSocket-Server aktivieren**.
2. Auf **Verbindungsinfo anzeigen** klicken, Port und Passwort in Streamer Mode auf der Seite **OBS** eintragen.
3. In deiner Szene muss eine **Bildschirmaufnahme** sein (keine Fenster- oder Spielaufnahme).

Streamer Mode legt in OBS die Szene **„Streamer Mode Masken“** an und hängt sie oben in deine aktive Szene. Ist OBS nicht
erreichbar, schwärzt die App sicherheitshalber direkt auf dem Bildschirm.

> 💡 **Discord ohne Balken auf deinem Bildschirm?** Teile in Discord die **OBS-Virtuelle-Kamera** oder einen
> **OBS-Vollbildprojektor** statt deines Bildschirms und wähle „Nur im Stream“.

## 🔄 Update

- Die App sucht beim Start nach neuen Versionen. Ist eine da, erscheint links unten **„Update installieren“**.
- Oder **`Update.cmd`** im App-Ordner doppelklicken, oder im Taskleisten-Menü **Nach Updates suchen**.

Das Repo ist privat: Die App nutzt deine GitHub-Anmeldung (GitHub-CLI `gh` oder Git Credential Manager), du musst nichts eintippen.

## 🔒 Datenschutz

Alles läuft **nur auf deinem PC**. Bildschirminhalte werden nirgendwohin geschickt und nicht gespeichert.
Einstellungen liegen in `%AppData%\StreamerMode\settings.json` (das OBS-Passwort verschlüsselt mit Windows-DPAPI),
das Protokoll in `log.txt` enthält keine erkannten Inhalte. Nur für Website-Icons wird einmalig das Icon der jeweiligen Seite geladen.

## ⚠️ Gut zu wissen

- Texterkennung ist sehr gut, aber nicht perfekt. **Mach vor dem ersten Stream eine Testaufnahme.**
- Neu erscheinender Text wird meist nach etwa 0,1–0,3 Sekunden abgedeckt, Balken verschwinden sofort, sobald an der Stelle etwas anderes steht (Fenster zu, gescrollt, gelöscht). Für heikle Apps den Modus schon vorher einschalten
  (Auslöser „App läuft“) oder den Durchblitz-Schutz nutzen.
- Exklusive Vollbild-Spiele liegen über dem Bildschirm-Overlay (in OBS wirken die Masken trotzdem).
- „Nicht stören“ schaltet Windows ohne offizielle Schnittstelle: Die App nutzt dieselben Schalter wie die Windows-Einstellungen.

## 🛠️ Für Entwickler

```bash
dotnet test tests/StreamerMode.Tests
```

```bash
dotnet publish src/StreamerMode.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o out
```

Neues Release (wie bei ClipForge und MorniLAN): Version in `src/StreamerMode.App/StreamerMode.App.csproj` erhöhen, pushen, dann auf GitHub **Actions → „Release“ → Run workflow**. GitHub baut `StreamerMode-Setup-<Version>.exe` und `StreamerMode.exe` und legt das Release an. Ein Tag `v1.2.3` startet es ebenfalls.

| Ordner | Inhalt |
|---|---|
| `src/StreamerMode.Core` | Erkennung, Auslöser-Logik, OBS-Protokoll – plattformunabhängig und getestet |
| `src/StreamerMode.App` | Windows-App (WPF): Oberfläche, Texterkennung, Overlay, OBS-Masken, Updates |
| `tests/StreamerMode.Tests` | 114 automatische Tests (Erkennung, OBS-Umrechnung, Websites, Auslöser) |

---

<p align="center"><sub>Verfasst mit Claude 🤖</sub></p>
