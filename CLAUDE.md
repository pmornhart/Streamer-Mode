# Streamer Mode

@STAND.md

## Vorgaben von Philip
- Repo: privat (`pmornhart/Streamer-Mode`).
- Update-Funktion: ja (App prüft GitHub-Releases, `Update.cmd` zum Doppelklicken).
- „Verfasst mit Claude 🤖“: ja – letzte Zeile jeder Commit-Message und Fußzeile im README.
- Sprache in App, README und Commits: Deutsch, einfach und klar.
- Aufwand standardmäßig Mittel.

## Bauen und testen
- Tests (laufen auch unter Linux): `dotnet test tests/StreamerMode.Tests`
- Die WPF-App braucht das offizielle Microsoft-.NET-SDK (das Ubuntu-Paket hat keine Windows-Desktop-Teile).
- Releases: Version in der csproj erhöhen, Philip startet Actions → „Release“ → Run workflow (oder Tag `v*`). Baut Setup.exe (Inno Setup) + StreamerMode.exe.
