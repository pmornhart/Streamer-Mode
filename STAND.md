# Stand

**Version 1.6.0**

## Fertig
- Erkennung von E-Mail, Telefon, IBAN, Kreditkarte, IP, Adresse, PLZ/Ort, Schlüsseln/Tokens, Stream-Keys, beschrifteten Werten, eigenen Begriffen
- Schneller Scan: Takt 50 ms, nur geänderte Bildschirmstreifen werden gelesen, große Änderungen in Stücken parallel (bis 4 Erkenner), Blitz-Durchgang ohne Vergrößerung bei großen Änderungen und genaues Nachlesen im nächsten ruhigen Takt, sofortiger Scan bei Fensterwechsel
- Meine Daten (eigene Seite): Namen, Benutzernamen, Telefon, E-Mail, Straße, PLZ/Ort, Sonstiges. Immer aktiv. Erkennt Tipp-Anfänge am Zeilenende (ab 4 Zeichen und halber Wortlänge), Nummern in jeder Schreibweise (+49/0049/0, ab 5 Ziffern beim Tippen), Namensteile einzeln, Lesefehler (1 Buchstabe, rn/m, i/l). Alte „eigene Begriffe“ landen unter Sonstiges
- Wo schwärzen: nur OBS (Masken-Szene), ganzer Bildschirm (Overlay) oder beides; ohne OBS automatisch Bildschirm
- Meld Studio: Verbindung über WebChannel (ws://127.0.0.1:13376, Qt-WebChannel-Protokoll, eigener Client in Core/Meld): an bei Stream/Aufnahme, blendet Masken-Ebene ein (setProperty visible), Status zeigt ob Ebene in aktueller Szene liegt. Ebenen anlegen/verschieben kann die Meld-Schnittstelle nicht
- Browser-Ebene für Meld/Streamlabs/XSplit: eingebauter Mini-Webserver auf 127.0.0.1:47920 (Seite + Server-Sent Events, Balken in Prozent des gewählten Monitors). Ist eine Ebene verbunden, zählt „Nur im Stream“ als bereit
- Durchblitz-Schutz: optionaler Render-Delay-Filter auf der Bildschirmaufnahme in OBS
- Auslöser: Apps (Liste mit Icons aus Startmenü + laufenden Programmen), Websites (Adressleiste per UI Automation oder Fenstertitel), OBS Stream/Aufnahme/geöffnet
- Andere Streaming-Programme (Meld Studio, Streamlabs, XSplit, Twitch Studio, PRISM, vMix): offen = Modus an, Schwärzen auf dem Bildschirm; Seite „OBS“ heißt jetzt „Streaming“
- „Ganz abdecken“ je App/Website
- Benachrichtigungen stumm (Fokus-Assistent + Registry, mit Wiederherstellung)
- Neues dunkles Design mit Seitenleiste, Änderungen gelten sofort
- Dashboard auf der Startseite: heute abgedeckt, gerade abgedeckt, Reaktionszeit, aktive Zeit, Funde nach Art, letzte Ereignisse (nur Arten, nichts gespeichert)
- Öffnen: Doppelklick zeigt immer das Fenster, zweiter Start holt das laufende Fenster nach vorn, Verknüpfung im Startmenü (immer) und auf dem Desktop (erster Start oder per Knopf)
- App-Icon, Banner, README mit echten Fotos (Workflow „Fotos“ startet die App auf Windows mit --screenshots und fotografiert die Schwärzung in Notepad)
- Overlay-Balken werden auf manchen Windows mitfotografiert (Windows Server 2025 nachgewiesen): unter den eigenen Balken wird der Inhalt per PrintWindow(PW_RENDERFULLCONTENT) vom Fenster darunter geholt
- Tempo 1.6: jeder Monitor hat eine eigene Schleife (Spiel/Video auf einem bremst den anderen nicht), Erkenner werden aus einem Pool geliehen; solange sich etwas ändert wird ohne Pause weitergelesen (4 ms), 2 s danach im 16-ms-Takt, sonst 50 ms; Balken werden mit Vorrang gezeichnet
- Balken verschwinden sofort: der RegionTracker merkt sich das Aussehen der Stelle (Helligkeit in 12×3 Feldern, ScreenOcr.Look). Sieht sie deutlich anders aus (≥35 % der Felder), geht der Balken im selben Takt, auch nach einem groben Durchgang. Sieht sie fast gleich aus (Lesefehler, Cursor), gilt die Haltezeit 250 ms. Zeigt die Stelle nur die Balkenfarbe (Overlay mitfotografiert), gilt ebenfalls die Haltezeit
- Diagnose: --ocr-dump <datei> (nur Fehlersuche), Masken-Seite /state
- Ziffern-Lesefehler (I/l/| → 1, O/o → 0) werden für Nummern zurückgerechnet
- Update-Funktion (GitHub-Releases, privat über gh/GCM-Token), Update.cmd
- GitHub Actions: Tests bei Push; „Download bauen“ legt bei jedem Push auf main die App und die Setup.exe als Artifact ab
- Release wie bei ClipForge/MorniLAN: Setup.exe mit Inno Setup (installer/StreamerMode.iss, pro Benutzer, ohne Admin), Workflow „Release“ per Run workflow (Version aus der csproj) oder Tag v*. Aus der Cloud-Sitzung werden weder Tag noch Release-Lauf gestartet, das klickt Philip

## Offen / zu prüfen
- Auf Windows Server 2025 (GitHub Actions) läuft die App: Seiten, Overlay und Erkennung von Name/Nummer/E-Mail/Adresse funktionieren. Rückmeldung von Philip auf seinem PC steht noch aus.
- OBS-Masken mit echtem OBS testen (Zuordnung Bildschirmaufnahme ↔ Monitor erfolgt über die Größe)
- Windows-OCR (en-US, Server 2025) liest die Notepad-Zeile „Kreditkarte: 4111 1111 1111 1111“ gar nicht – Erkennung selbst klappt im Test. Auf Philips PC prüfen
- Meld-Anbindung und Browser-Ebene mit echtem Meld Studio testen (Protokoll nach Doku, nicht gegen echtes Meld geprüft; Fernsteuerung evtl. in Meld erlauben)
- Prozessnamen von Meld Studio & Co. auf echtem Windows prüfen (geraten: MeldStudio.exe usw.)
- Tempo und CPU-Last auf echtem Windows messen (Takt 50 ms, parallele Erkennung)
