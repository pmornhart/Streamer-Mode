# Stand

**Version 1.1.0**

## Fertig
- Erkennung von E-Mail, Telefon, IBAN, Kreditkarte, IP, Adresse, PLZ/Ort, Schlüsseln/Tokens, Stream-Keys, beschrifteten Werten, eigenen Begriffen
- Schneller Scan: nur geänderte Bildschirmstreifen werden neu gelesen, Takt 150 ms, sofortiger Scan bei Fensterwechsel
- Wo schwärzen: nur OBS (Masken-Szene), ganzer Bildschirm (Overlay) oder beides; ohne OBS automatisch Bildschirm
- Durchblitz-Schutz: optionaler Render-Delay-Filter auf der Bildschirmaufnahme in OBS
- Auslöser: Apps (Liste mit Icons aus Startmenü + laufenden Programmen), Websites (Adressleiste per UI Automation oder Fenstertitel), OBS Stream/Aufnahme/geöffnet
- „Ganz abdecken“ je App/Website
- Benachrichtigungen stumm (Fokus-Assistent + Registry, mit Wiederherstellung)
- Neues dunkles Design mit Seitenleiste, Änderungen gelten sofort
- App-Icon, Banner, README
- Update-Funktion (GitHub-Releases, privat über gh/GCM-Token), Update.cmd
- GitHub Actions: Tests bei Push, Release-Build bei Tag v*

## Offen / zu prüfen
- Auf echtem Windows noch nicht getestet (gebaut in der Cloud unter Linux). Erste Rückmeldung von Philip abwarten.
- OBS-Masken mit echtem OBS testen (Zuordnung Bildschirmaufnahme ↔ Monitor erfolgt über die Größe)
- Screenshot der App fürs README nachreichen
