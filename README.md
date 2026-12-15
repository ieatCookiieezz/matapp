# MatApp – Materialanforderung Holzbau Rheingau GmbH

Schulprojekt Anwendungsentwicklung, Klasse 12BE15, FIAE-Gruppe 4.
Alle Personen und Projekte in den Testdaten sind frei erfunden.

## Ordner

| Ordner     | Inhalt |
|------------|--------|
| `backend/` | REST-API (C#, ASP.NET Core Minimal API, EF Core + Pomelo), liefert auch die Büro-Oberfläche aus (`wwwroot/`) |
| `android/` | Android-App (.NET MAUI, eine .apk, Ansicht Monteur oder Lager je nach Anmeldung) |
| `db/`      | Datenbankschema für MariaDB (`MatApp_Schema_MariaDB.sql`) und Änderungsskripte (`aenderungen/`) |
| `docs/`    | Dokumentation, u. a. [REST-Endpunkte](docs/REST-Endpunkte.md) |
| `infra/`   | Einrichtungsskripte (feste IP, Domäne, AD) und Betriebsskripte (`infra/skripte/`, B3.8) |

## Produktivserver

| Was               | Wert |
|-------------------|------|
| Server            | `DC01` (Windows Server 2025 auf Proxmox, 10.93.128.121), zugleich Domänencontroller |
| Domäne            | `holzbauer.local` (NetBIOS `HOLZBAUER`) |
| Adresse der App   | `https://matapp.holzbauer.local` (DNS-A-Eintrag, selbstsigniertes Zertifikat) |
| Datenbank         | MariaDB, Datenbank `matapp`, nur `127.0.0.1:3306`; Konten `matapp_api`, `matapp_report`, `matapp_backup` |
| Dienst            | Windows-Dienst `MatApp` (Kestrel: `https://*:443`, lokal `http://localhost:5080`) |
| Ablage            | `C:\MatApp\{app,fotos,logs,sicherung,versionen,skripte,download,zertifikat,geheim}` |
| Geheimnisse       | nur in `C:\MatApp\geheim` (nur Administratoren) und den Dienst-Umgebungsvariablen `MATAPP_DB`, `MATAPP_JWT_KEY` |
| AD-Rollengruppen  | `GG_MatApp_Monteur`, `_Buero`, `_Lager`, `_GF`, `_Admin` (OU `Gruppen`) |

## Einrichtung (Reihenfolge)

1. `infra/01_feste_ip.ps1`, `infra/02_dc_hochstufen.ps1` – entfällt auf DC01 (ist bereits DC)
2. `infra/skripte/01_Konten_anlegen.ps1 -Csv infra/skripte/konten_neu.csv` – OUs, Gruppen, Benutzer, `svc_matapp`
3. MariaDB: `db/MatApp_Schema_MariaDB.sql`, danach `db/aenderungen/*.sql` in Datumsreihenfolge
4. `infra/skripte/00_MatApp_einrichten.ps1` – Ordner, DB-Kennwörter, Dienst, Zertifikat, DNS, Firewall, Aufgabenplanung
5. `backend/paket_bauen.ps1` → `infra/skripte/06_Ausrollen.ps1 -Paket backend/dist/matapp_<ver>.zip -Sofort`
6. `android/apk_bauen.ps1` → `C:\MatApp\download\matapp.apk` (Download über `/konto.html`)
7. Büro-Oberfläche als Admin: unter »Geräte« das Wandtablet registrieren → **QR-Code** mit dem Tablet scannen
   (App beim ersten Start: »QR-Code scannen«); unter »Personen / PIN« die PINs einrichten – nur der Admin darf das

## Abläufe in der App

| Gerät | Anmeldung | Ablauf |
|---|---|---|
| Eigenes Handy (Monteur, z. B. m.brenner) | einmal Windows-Konto | Meine Anforderungen → Neue Anforderung in 4 Schritten (Projekt vorbelegt, Artikel mit − / +, Foto, Prüfen) → Detail mit Verlauf, »Fehlteile nachfordern« |
| Wandtablet | Profilkachel (alle aus GG_MatApp_Monteur/Lager vorgegeben) + PIN; neue Personen: »Zugang anfragen« → Ticket beim Admin | Lager: **Bestellungen** (vom Büro freigegeben) auswählen → **Zu packen** → gepackt → **Gepackt** → geliefert; Monteur: wie am Handy |
| Büro-PC | Windows-Anmeldung im Browser | Eingang → prüfen → freigeben / ablehnen / Rückfrage; Admin: Geräte (QR-Code), Personen / PIN, Tickets |

## Betriebsskripte (B3.8, `infra/skripte/`)

| Skript | Zweck | Aufgabenplanung |
|---|---|---|
| `01_Konten_anlegen.ps1` | AD-Konten aus CSV, Gruppen nach Abteilung und MatApp-Rolle, Startkennwörter | – |
| `02_Konten_sperren.ps1` | Austritt/Saisonende: deaktivieren, Gruppen entfernen, nach OU `Ausgeschieden` | täglich 00:30 (`-Abgelaufene`) |
| `03_Sicherung_erstellen.ps1` | `mariadb-dump` + Fotos, Aufbewahrung, optional Wiederherstellungstest | 06:00, dann stündlich bis 18:00 |
| `04_Sicherung_pruefen.ps1` | letzte Sicherung vorhanden, aktuell, vollständig? | 07:00 |
| `05_Speicherplatz_pruefen.ps1` | Freigaben und Datenträger, Warnung 20 %, kritisch 10 % | 07:15 |
| `06_Ausrollen.ps1` | neue Version nur 06–18 Uhr, mit Sicherung, Health-Check und Rückfall | – |
| `07_AD_uebertragen.ps1` | AD-Struktur (OUs, Gruppen inkl. AGDLP, Benutzer, svc_matapp) exportieren / auf andere Domäne einspielen | – |

Meldungen gehen ins Ereignisprotokoll (Quelle `MatApp-Skripte`) und nach `C:\MatApp\logs\skripte`.

## Auf eine andere Test-Instanz übertragen

1. Auf dem Ziel-DC das Repository klonen (oder `infra/skripte` kopieren).
2. AD einspielen – `ad_struktur.json` ist der exportierte Stand von DC01 (ohne Kennwörter/SIDs):
   ```powershell
   cd infra\skripte
   .\07_AD_uebertragen.ps1 -Import -WhatIf               # Probelauf
   .\07_AD_uebertragen.ps1 -Import -OhneKennwortwechsel  # Testinstanz
   ```
   Neue Startkennwörter: `C:\MatApp\geheim\startkennwoerter_<Zeit>.csv`. Nur Gruppen: `-NurGruppen`.
   Nach Änderungen am AD der Quelle neu exportieren: `.\07_AD_uebertragen.ps1 -Export`.
3. Weiter mit Schritt 3–7 der Einrichtung (MariaDB, `00_MatApp_einrichten.ps1`, Ausrollen, APK).
   Die Domäne erkennt die Einrichtung selbst; in der App unter »Einstellungen« die Server-Adresse
   des Ziels eintragen (Standard ist `https://10.93.128.121`).
4. Freigaben/NTFS-Rechte der Abteilungslaufwerke werden nicht übertragen – die DL_*-Gruppen sind
   aber angelegt und können direkt berechtigt werden.

## Abweichungen vom Entwurf

- .NET 11 statt .NET 10 (auf dem Server installiertes SDK).
- Android-Oberfläche in C# statt XAML (gleiches MAUI, weniger Dateien).
- Zusätzliche Endpunkte: `GET /auth/windows` (Windows-Anmeldung am Büro-PC), `/geraete/profile`,
  `/benutzer/{id}/pin-entsperren`, `/artikel/import` – siehe [docs/REST-Endpunkte.md](docs/REST-Endpunkte.md).

## Regeln

- **Keine Kennwörter, Tokens, Zertifikate oder Keystores committen.** Sie liegen in `C:\MatApp\geheim`.
- Vor dem Arbeiten `pull`, danach `commit` und `push`.
- Kleine Commits mit verständlicher Nachricht, z. B.
  `Packliste: Endpunkt GET /api/v1/packliste`.
