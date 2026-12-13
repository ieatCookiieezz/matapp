# MatApp – Materialanforderung Holzbau Rheingau GmbH

Schulprojekt Anwendungsentwicklung, Klasse 12BE15, FIAE-Gruppe 4.
Alle Personen und Projekte in den Testdaten sind frei erfunden.

## Ordner

| Ordner     | Inhalt |
|------------|--------|
| `backend/` | REST-API (C#, ASP.NET Core, EF Core + Pomelo), liefert auch die Büro-Oberfläche aus |
| `android/` | Android-App (eine .apk, Ansicht Monteur oder Lager je nach Rolle) |
| `db/`      | Datenbankschema für MariaDB und spätere Änderungsskripte |
| `docs/`    | Dokumentation A1–A4, Diagramme, Übergabeprotokolle Ü1–Ü4 |
| `infra/`   | Einrichtungsskripte für den Server (feste IP, Domäne, AD-Gruppen) |

## Testumgebung

| Was               | Wert |
|-------------------|------|
| Server            | `SRV-MATAPP` (Windows Server 2025, 192.168.2.213) |
| Domäne            | `holzbau.internal` (NetBIOS `HOLZBAU`) |
| Datenbank         | MariaDB, Datenbank `matapp`, nur `127.0.0.1:3306` |
| Fotoablage        | `C:\MatApp\fotos` |
| AD-Rollengruppen  | `GG_MatApp_Monteur`, `_Buero`, `_Lager`, `_GF`, `_Admin` |

## Regeln

- **Keine Kennwörter, Tokens oder Zertifikate committen.** Sie stehen in lokalen
  Konfigurationsdateien, die `.gitignore` ausschließt.
- Vor dem Arbeiten `pull`, danach `commit` und `push`.
- Kleine Commits mit verständlicher Nachricht, z. B.
  `Packliste: Endpunkt GET /api/v1/packliste`.
