<p align="center"><img src="branding/png/thixspace-full.png" alt="ThixSpace" width="440"></p>

# ThixSpace

**Speicheranalyse für Windows, macOS und Linux** – eine interaktive Karte zeigt, was deine Laufwerke und Netzwerkfreigaben füllt,
und jede neue Analyse zeigt, was seit der letzten gewachsen oder geschrumpft ist. Inspiriert von WinDirStat und dem
Speicheranalysator von Synology, im Look der Mat-Familie.

- **Interaktive Karte (Treemap)**: jede Datei ist eine Kachel so groß wie ihr Anteil, Ordner rahmen ihren Inhalt ein, die Farbe
  sagt die Art (Videos, Bilder, Audio, Dokumente, Archive, Programme, Entwicklung, System & Cache, Sonstige). Klick wählt,
  Doppelklick zoomt in den Ordner, der Pfad darüber zoomt wieder hinaus, Rechtsklick öffnet das Menü.
- **Liste daneben in Tabs**: *Ordner* als Baum mit Anteil, Größe und Veränderung, *Größte Dateien*, *Veränderungen* (was seit
  der gewählten früheren Analyse dazukam, wuchs, schrumpfte oder verschwand) und *Dateitypen* (Klick hebt die Art auf der Karte hervor).
  Liste und Karte wählen immer dasselbe.
- **Direkt öffnen und löschen**: Öffnen, im Explorer/Finder zeigen, Pfad kopieren – und Löschen (lokal in den Papierkorb,
  auf einer Freigabe endgültig, mit Rückfrage). Die Karte rechnet sofort neu.
- **Quellen**: Laufwerke, Ordner und **SMB-Freigaben** (`\\nas\daten` bzw. `smb://nas/daten`, optional mit Benutzer und
  Passwort – das Passwort bleibt geschützt auf dem Computer). Beim ersten Start werden die Laufwerke des Computers als Quellen angelegt.
- **Analysen bleiben gespeichert**: je Quelle die letzten 5 … 50 (oder alle). Jede neue Analyse wird mit der vorherigen
  verglichen – Kennzahl „Veränderung“, Färbung „nach Veränderung“ (rot gewachsen, blau geschrumpft) und die Liste der Veränderungen.
- **Automatisch analysieren** (täglich, wöchentlich, monatlich) im Hintergrund, mit einer Mitteilung, was sich verändert hat.
- **MatCloud** (die Cloud der Thix-Apps): Quellen und Analysen sind auf all deinen PCs und Macs gleich – du siehst auch die
  Laufwerke deiner anderen Computer und wie sie wachsen. Ein Laufwerk wird nur auf seinem Computer analysiert, eine Freigabe überall.
- **Tray / Menüleiste** (mit „Anwendung ins Tray minimieren“), **Autostart**, **Setup** (Windows) bzw. **App-Bundle + DMG** (macOS), **OTA-Updates** mit optionalem
  **Full-Auto-Update**, hell und dunkel.

| Karte (hell) | Karte (dunkel) |
|---|---|
| ![Karte](docs/images/main-map-light.png) | ![Karte dunkel](docs/images/main-map-dark.png) |

| Färbung nach Veränderung | Quellen | Analysen |
|---|---|---|
| ![Veränderungen](docs/images/main-map-changes-light.png) | ![Quellen](docs/images/main-sources-light.png) | ![Analysen](docs/images/main-analyses-light.png) |

| Quelle (SMB-Freigabe) | Einstellungen | Cloud: im Browser anmelden |
|---|---|---|
| ![Quelle](docs/images/main-source-light.png) | ![Einstellungen](docs/images/main-settings-light.png) | ![Cloud](docs/images/main-cloud-light.png) |

## Bedienung

| Taste / Maus | Wirkung |
|---|---|
| Klick auf eine Kachel oder Zeile | wählen (Karte und Liste zeigen dasselbe) |
| Doppelklick / `Enter` in der Liste | in den Ordner zoomen (eine Datei: öffnen) |
| `Rücktaste` | eine Ebene höher |
| `Entf` (macOS `⌘ + ⌫`) | löschen (mit Rückfrage, abschaltbar) |
| Rechtsklick | Öffnen, Im Explorer/Finder zeigen, Pfad kopieren, Hineinzoomen, Löschen |
| `F5` | die Quelle neu analysieren |
| `→` `←` in der Liste | Ordner auf- / zuklappen |
| `Strg/⌘ + 1 / 2 / 3` | Karte / Quellen / Analysen |
| `Strg/⌘ + N` | neue Quelle |
| `Strg/⌘ + ,` | Einstellungen |
| `Strg/⌘ + B` | Menü ein- / ausklappen |
| `Esc` | zurück zur Karte |

Die Version unten links („Version 1.0.0 · release“) öffnet „Über ThixSpace“.

## Installation

**Windows** – `ThixSpaceSetup.exe` aus dem [Release-Kanal](https://github.com/Real-TTX/ThixSpace/releases/tag/release-channel)
starten. Installiert pro Benutzer nach `%LocalAppData%\Programs\ThixSpace` (ohne Administratorrechte), mit Startmenü,
„Installierte Apps“, optional Autostart, Desktop-Verknüpfung und automatischen Updates (vorausgewählt). Auch über den
**MatLauncher** installierbar (Store der Thix-Apps). Deinstallieren über „Installierte Apps“.

**„Anwendung ins Tray minimieren“** – fragt das Setup wie den Autostart (beides zunächst aus), Einstellungen › Allgemein ändert es.
An: Schließen versteckt das Fenster nur, ThixSpace läuft im Infobereich bzw. in der Menüleiste weiter (auf dem Mac dann ohne
Symbol im Dock) und analysiert dort auf Wunsch regelmäßig; der Autostart startet es unsichtbar dort, ganz beenden geht über
„Beenden“ im Symbol. Aus (Standard): kein Symbol im Infobereich, Schließen beendet ThixSpace, jeder Start öffnet das Fenster.

Tray-Standard (entschieden 13.12.2026): „Anwendung ins Tray minimieren“ aus, Autostart aus – ThixSpace ist ein gewöhnliches Programm.
Der Autostart-Standard gilt nur für Neuinstallationen; ein eingerichteter Autostart bleibt. Auf dem Mac noch ungetestet.

**macOS** – `ThixSpace-macOS-arm64.dmg` (Apple Silicon) bzw. `-x64.dmg` (Intel) öffnen und ThixSpace in „Programme“ ziehen.
Die App ist (noch) ad hoc signiert: beim ersten Start Rechtsklick › Öffnen. Für geschützte Ordner (Schreibtisch, Dokumente,
Downloads, andere Volumes) fragt macOS einmal; mit „Festplattenvollzugriff“ liest ThixSpace alles.

**Cloud** – die Cloud ist **MatCloud**, die gemeinsame Cloud aller Thix-Apps (eigenes Repository `MatCloud`, Docker, Port 4950).
In ThixSpace unter Einstellungen › Cloud die Adresse eingeben und **„Im Browser anmelden“** wählen (oder mit Benutzername und
Passwort). Über den MatLauncher installiert, ist ThixSpace gleich angemeldet.

- **Linux** (x64): `ThixSpace-linux-x64.tar.gz` entpacken und `./install.sh` starten – ohne Root-Rechte; `./install.sh --remove` entfernt es wieder.

## Versionen, Kanäle, Updates

| Branch | Version | Desktop-Kanal |
|---|---|---|
| `main` | `0.1.<build>-<datum>` (z. B. `0.1.42-20261123`) | `release-channel` + Release `v<version>` |
| `dev` | `nightly-<build>-<datum>` | `nightly-channel` |
| sonst / lokal | `local-<datum>` | – (keine Updates) |

Jede installierte Version prüft beim Start und alle 6 Stunden ihren eigenen Kanal (abschaltbar); mit „Updates automatisch
installieren“ (Full-Auto-Update, bei neuen Installationen an) wird ohne Rückfrage aktualisiert und neu gestartet.
Nach dem Update startet ThixSpace wieder: mit seinem Fenster, wenn das Update dort mit „Update installieren“ angestoßen wurde
oder das Fenster offen war, sonst still im Tray bzw. in der Menüleiste (nur mit „Anwendung ins Tray minimieren“, sonst mit Fenster).

## Für Administratoren

Richtlinien (Wert 1): Windows `HKLM\SOFTWARE\Policies\ThixSpace`, macOS Konfigurationsprofil `info.schmoldt.thixspace`.

| Richtlinie | Wirkung |
|---|---|
| `LockConfiguration` | Einstellungen nur lesbar |
| `DisableCloud` | keine Verbindung zur MatCloud |
| `DisableUpdates` | keine Update-Prüfung, keine Installation |
| `DisableDelete` | ThixSpace zeigt und öffnet, löscht aber nichts |
| `DisableShares` | keine Netzwerkfreigaben als Quellen |

## Entwicklung

```bash
dotnet build ThixSpace.slnx
dotnet test tests/ThixSpace.Tests
dotnet run --project src/ThixSpace -- --snapshot docs/images   # alle Fenster als PNG (hell/dunkel) mit Beispieldaten
```

- Tests: Scanner, gespeicherte Bäume, Vergleich, Treemap, Quellen mit allen Prüfungen, Löschen (nie das System, nur der
  Testordner), Sync zweier Computer gegen eine MatCloud im Speicher (`FakeCloud`) und die Oberfläche headless gerendert.
- `ThixSpace.exe --self-test <bericht.txt>` prüft das veröffentlichte (getrimmte) Programm selbst; die CI führt das bei jedem Windows-Build aus.
- `THIXSPACE_DATA_DIR=<ordner>` startet die App mit eigenem Datenordner (eigene Instanz, berührt nichts Installiertes).
- Logo und Icons: `branding/` ([branding/README.md](branding/README.md)).
- Aufbau und Regeln: [CLAUDE.md](CLAUDE.md).

© Matthias Schmoldt
