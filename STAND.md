# Stand

**Version 1.2.0**

## Fertig
- Erkennung von E-Mail, Telefon, IBAN, Kreditkarte, IP, Adresse, PLZ/Ort, Schlüsseln/Tokens, Stream-Keys, beschrifteten Werten, eigenen Begriffen
- Schneller Scan: Takt 50 ms, nur geänderte Bildschirmstreifen werden gelesen, große Änderungen in Stücken parallel (bis 4 Erkenner), Blitz-Durchgang ohne Vergrößerung bei großen Änderungen und genaues Nachlesen im nächsten ruhigen Takt, sofortiger Scan bei Fensterwechsel
- Wo schwärzen: nur OBS (Masken-Szene), ganzer Bildschirm (Overlay) oder beides; ohne OBS automatisch Bildschirm
- Durchblitz-Schutz: optionaler Render-Delay-Filter auf der Bildschirmaufnahme in OBS
- Auslöser: Apps (Liste mit Icons aus Startmenü + laufenden Programmen), Websites (Adressleiste per UI Automation oder Fenstertitel), OBS Stream/Aufnahme/geöffnet
- Andere Streaming-Programme (Meld Studio, Streamlabs, XSplit, Twitch Studio, PRISM, vMix): offen = Modus an, Schwärzen auf dem Bildschirm; Seite „OBS“ heißt jetzt „Streaming“
- „Ganz abdecken“ je App/Website
- Benachrichtigungen stumm (Fokus-Assistent + Registry, mit Wiederherstellung)
- Neues dunkles Design mit Seitenleiste, Änderungen gelten sofort
- App-Icon, Banner, README
- Update-Funktion (GitHub-Releases, privat über gh/GCM-Token), Update.cmd
- GitHub Actions: Tests bei Push, Release-Build bei Tag v*

## Offen / zu prüfen
- Auf echtem Windows noch nicht getestet (gebaut in der Cloud unter Linux). Erste Rückmeldung von Philip abwarten.
- OBS-Masken mit echtem OBS testen (Zuordnung Bildschirmaufnahme ↔ Monitor erfolgt über die Größe)
- Prozessnamen von Meld Studio & Co. auf echtem Windows prüfen (geraten: MeldStudio.exe usw.)
- Tempo und CPU-Last auf echtem Windows messen (Takt 50 ms, parallele Erkennung)
- Screenshot der App fürs README nachreichen
