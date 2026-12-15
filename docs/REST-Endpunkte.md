# MatApp – REST-Endpunkte (Version 1)

Basis-URL: `https://matapp.holzbauer.local/api/v1` (im Server lokal zusätzlich `http://localhost:5080/api/v1`).
Alle Aufrufe mit JSON (camelCase). Außer `/health`, `/auth/token`, `/auth/pin` und `/geraete/profile` verlangt
jeder Aufruf den Header `Authorization: Bearer <token>`. Die maschinenlesbare Beschreibung erzeugt die API selbst:
**OpenAPI** unter `/openapi/v1.json`, **Swagger UI** unter `/swagger`.

## Antwortcodes und Fehlerformat

| Code | Bedeutung |
|------|-----------|
| 200 / 201 | erfolgreich / angelegt |
| 400 | Eingabe fehlerhaft (Meldung sagt, was fehlt) |
| 401 | nicht angemeldet, Token abgelaufen, PIN falsch |
| 403 | Rolle fehlt, Vier-Augen-Prinzip, PIN gesperrt |
| 404 | nicht gefunden **oder für diese Person nicht sichtbar** (A2 Kap. 4.2) |
| 409 | Konflikt: Version veraltet, Statuswechsel nicht erlaubt, doppelt |
| 503 | Datenbank/AD nicht erreichbar |

Fehler kommen immer als `{ "fehler": "Text für den Nutzer", "code": "VERSION" }`.
Codes: `EINGABE`, `ROLLE`, `NICHT_GEFUNDEN`, `KONFLIKT`, `VERSION`, `STATUSWECHSEL`, `NICHT_AENDERBAR`,
`VIER_AUGEN`, `DOPPELT`, `PRUEFSUMME`, `ANMELDUNG`, `KONTO_GESPERRT`, `KEINE_ROLLE`, `GERAET`, `KEINE_PIN`,
`PIN_FALSCH`, `PIN_PAUSE`, `PIN_GESPERRT`, `AD`, `SERVER`, `NICHT_UEBERNOMMEN`, `SCHON_UEBERNOMMEN`, `ZU_VIELE`.

Rollen kommen aus den AD-Gruppen: `GG_MatApp_Monteur` → MONTEUR, `_Buero` → BUERO, `_Lager` → LAGER,
`_GF` → GF, `_Admin` → ADMIN.

## Übersicht und Nutzung durch die Oberflächen

Spalte „Genutzt von“: **B** = Büro-Oberfläche im Browser (`wwwroot/buero.html`, `index.html`, `konto.html`),
**M** = Android-App Ansicht Monteur (Handy), **L** = Android-App Ansicht Lager (Wandtablet).

### Anmeldung

| Methode | Pfad | Rollen | Genutzt von | Zweck |
|---|---|---|---|---|
| POST | `/auth/token` | alle (ohne Token) | B, M | AD-Benutzer + Kennwort prüfen, Token (12 h) ausgeben. Body `{benutzername, kennwort}` |
| GET | `/auth/windows` | Windows-Anmeldung (Negotiate) | B | Automatische Anmeldung am Büro-PC per Kerberos/NTLM, gibt Token aus |
| POST | `/auth/erneuern` | alle mit AD-Token | B, M | Token erneuern, AD-Gruppen neu lesen |
| POST | `/auth/pin` | Wandtablet (Header `X-Geraete-Token`) | L | Profil + PIN prüfen → Token mit den Rollen MONTEUR und/oder LAGER (nie Büro/GF/Admin), Gerät; 10 min (Lager) bzw. 20 min (Monteur), Antwort enthält `rollen`. Body `{benutzerId, pin}`. 5 Fehlversuche → 5 min Pause, 10 → gesperrt |
| GET | `/me` | alle | B | eigener Name, Rollen, PIN gesetzt?, Startseite |
| PUT | `/me/pin` | – | – | **entfallen** (seit 15.12.): antwortet 403 mit Hinweis – die PIN richtet nur der Admin ein (`PUT /benutzer/{id}/pin`) |

### Stammdaten

| Methode | Pfad | Rollen | Genutzt von | Zweck |
|---|---|---|---|---|
| GET | `/artikel?geaendertSeit=…&suche=…&typ=…` | MONTEUR, BUERO, GF, LAGER | B, M | Artikelliste; mit `geaendertSeit` nur Änderungen (inkl. deaktivierter) – Offline-Kopie der App. Preis nur für BUERO/GF |
| POST | `/artikel` | BUERO | B | Artikel anlegen |
| PUT | `/artikel/{id}` | BUERO; LAGER nur `lagerortId` | B | Artikel ändern |
| POST | `/artikel/import` | BUERO | B | CSV-Import (Datei oder `text/csv`), doppelte Artikelnummern werden abgewiesen |
| GET | `/projekte?alle=true` | alle Fachrollen | B, M | aktive Projekte mit Kostenstelle (`alle` nur BUERO/GF) |
| POST | `/projekte` | BUERO | B | Projekt anlegen |
| PUT | `/projekte/{id}` | BUERO | B | Projekt ändern / abschließen (`aktiv:false`) |
| GET / POST | `/kostenstellen` | BUERO, GF / BUERO | B | Kostenstellen lesen / anlegen |
| GET / POST | `/lagerorte` | BUERO, GF, LAGER / BUERO | B | Lagerorte lesen / anlegen |
| GET | `/bestand?unterMindest=true` | BUERO, GF, LAGER | B | Bestand = Summe der Buchungen (Sicht `v_bestand`) |

### Anforderungen

| Methode | Pfad | Rollen | Genutzt von | Zweck |
|---|---|---|---|---|
| GET | `/anforderungen?status=A,B&projekt=…&suche=…&offen=true` | alle Fachrollen, gefiltert | B, M | Liste. MONTEUR nur eigene, LAGER nur FREIGEGEBEN/GEPACKT |
| GET | `/anforderungen/{id}` | gefiltert | B, M | Detail mit Positionen, Fotos, Verlauf, Nachrichten |
| PUT | `/anforderungen/{id}` | MONTEUR, BUERO | B, M | **Anlegen** mit der UUID der App (201). Erneutes Senden ohne `version` → 200, nichts doppelt (Idempotenz). **Ändern** mit `version` nur bis zur Freigabe (sonst 409) |
| POST | `/anforderungen/{id}/fotos` | MONTEUR, BUERO | M | Foto (multipart: `datei`, `fotoId`, `sha256`, `aufgenommenAm`). Prüfsumme falsch → 400 `PRUEFSUMME`; gleiche `fotoId` erneut → 200 |
| GET | `/fotos/{id}` | wer die Anforderung sehen darf | B | Fotodatei |
| POST | `/anforderungen/{id}/status` | je nach Wechsel | B, L, M | Statuswechsel. Body `{neuerStatus, version, kommentar?, projektId?, gepackt?:[{positionId, menge}]}` |
| POST | `/anforderungen/{id}/nachrichten` | MONTEUR (eigene), BUERO, GF | B, M | Rückfrage/Antwort. Antwort des Monteurs auf RUECKFRAGE setzt zurück auf ANGEFORDERT |

Beispiel Anlegen (App, offline erzeugte UUID):

```http
PUT /api/v1/anforderungen/6f1c2a7e-3b1d-4c55-9a51-2f0f6c1d9e01
{ "projektId": 1, "benoetigtBis": "2026-12-16", "dringlichkeit": "EILIG", "bemerkung": "Hintereingang",
  "erstelltAm": "2026-12-14T07:12:00+01:00",
  "positionen": [ { "artikelId": 1, "menge": 3 }, { "freitext": "Dachlatte 30x50, 4 m", "menge": 20 } ] }
```

Das Büro erfasst für einen Monteur mit zusätzlich `"angefordertVon": <benutzerId>` → Vermerk `erfasstVon`.

### Statuswechsel (A2 Kap. 4)

| nach | von | wer | Pflicht |
|---|---|---|---|
| RUECKFRAGE | ANGEFORDERT | BUERO, GF | `kommentar` (wird Nachricht), Vier-Augen |
| ANGEFORDERT | RUECKFRAGE | eigener MONTEUR, BUERO | – |
| FREIGEGEBEN | ANGEFORDERT, RUECKFRAGE | BUERO, GF | Projekt zugeordnet (`projektId` darf mitkommen), Vier-Augen |
| ABGELEHNT | ANGEFORDERT, RUECKFRAGE | BUERO, GF | `kommentar` = Begründung, Vier-Augen |
| GEPACKT | FREIGEGEBEN | LAGER **nur PIN-Sitzung am Wandtablet** | bucht Abgang im Lager |
| GELIEFERT | GEPACKT | LAGER nur PIN-Sitzung | – |
| ABGESCHLOSSEN | GELIEFERT | BUERO, GF | – |
| STORNIERT | ANGEFORDERT, RUECKFRAGE (Monteur eigene); bis GEPACKT (BUERO) | MONTEUR, BUERO | `kommentar` = Begründung |

Rolle darf den Zielstatus nicht setzen → **403**; aus dem aktuellen Status nicht erreichbar oder `version` veraltet → **409**.
Vier-Augen-Prinzip: Wer angefordert **oder** erfasst hat, darf nicht freigeben/ablehnen/rückfragen (403 `VIER_AUGEN`,
zusätzlich CHECK-Constraint `ck_anf_vier_augen` in der Datenbank).

### Lager und Geräte

| Methode | Pfad | Rollen | Genutzt von | Zweck |
|---|---|---|---|---|
| GET | `/packliste?status=BESTELLUNGEN\|FREIGEGEBEN\|GEPACKT` | LAGER (nur PIN-Sitzung) | L | Drei Reiter: `BESTELLUNGEN` = freigegeben, noch niemandem zugeordnet · `FREIGEGEBEN` = »Zu packen« (übernommen, eigene zuerst, `uebernommenVon`, `eigene`) · `GEPACKT` = wartet auf Lieferung. Lagerort je Position, »eilig« oben |
| POST | `/anforderungen/{id}/uebernehmen` | LAGER (nur PIN-Sitzung) | L | Bestellung übernehmen → »Zu packen«. Body `{version}`. Schon übernommen → 409 `SCHON_UEBERNOMMEN` |
| POST | `/anforderungen/{id}/zurueckgeben` | LAGER (nur PIN-Sitzung) | L | Übernommene Bestellung zurück in »Bestellungen«. Body `{version}` |
| GET | `/geraete/profile` | Wandtablet (Header `X-Geraete-Token`) | L | Profilkacheln: **alle** Personen mit Rolle LAGER oder MONTEUR (vom Server alle 15 min aus dem AD übernommen), `rollen`, PIN gesetzt/gesperrt |
| POST | `/geraete/zugangsanfrage` | Wandtablet (Header `X-Geraete-Token`) | L | Ticket an den Admin: Body `{name, rolleWunsch: MONTEUR\|LAGER, nachricht}`; höchstens 10 offene je Gerät |
| GET | `/geraete` | ADMIN | B | registrierte Geräte |
| POST | `/geraete` | ADMIN | B | Wandtablet registrieren → `geraeteToken`, `einrichtung` (`matapp://einrichten?server=…&token=…`) und `qrCode` (PNG als Data-URL) – nur einmal angezeigt; gespeichert wird SHA-256 |
| POST | `/geraete/{id}/sperren` | ADMIN | B | Gerät sperren – alle Sitzungen sofort ungültig |
| POST | `/geraete/{id}/token` | ADMIN | B | neues Gerätetoken mit neuem QR-Code |
| GET | `/zugangsanfragen?offen=true` | ADMIN | B | Tickets vom Wandtablet |
| POST | `/zugangsanfragen/{id}/erledigen` | ADMIN | B | Ticket schließen. Body `{status: ERLEDIGT\|ABGELEHNT, antwort}` |
| GET | `/benutzer?rolle=MONTEUR` | BUERO, GF, ADMIN | B | Personen mit Rollen und PIN-Zustand |
| POST | `/benutzer/abgleichen` | ADMIN | B | Mitglieder der AD-Gruppen GG_MatApp_* sofort übernehmen (läuft sonst alle 15 min) |
| PUT | `/benutzer/{id}/pin` | ADMIN (nicht per PIN-Sitzung) | B | PIN (4–6 Ziffern, nicht 1111/1234) einrichten oder ändern. Body `{pin}` |
| DELETE | `/benutzer/{id}/pin` | ADMIN | B | PIN entfernen – Profil am Tablet gesperrt |
| POST | `/benutzer/{id}/pin-entsperren` | BUERO, ADMIN | B | PIN-Sperre nach Fehlversuchen aufheben |

Ablauf im Lager: Büro gibt frei → **Bestellungen** → Lagerist wählt aus und übernimmt → **Zu packen** →
`GEPACKT` (vorher übernehmen, sonst 409 `NICHT_UEBERNOMMEN`) → **Gepackt** → `GELIEFERT`.

### Berichte und Betrieb

| Methode | Pfad | Rollen | Genutzt von | Zweck |
|---|---|---|---|---|
| GET | `/berichte/monat?jahr=…&monat=…&format=pdf\|json` | BUERO, GF | B | Monatsreport je Baustelle (PDF Standard) |
| GET | `/health` | ohne Anmeldung | Überwachung, Skript »Ausrollen« | `{status, version, datenbank, fotoablage}`; 200 = ok, 503 = Fehler |

### Weitere Adressen (keine API)

| Pfad | Inhalt |
|---|---|
| `/` | Anmeldeseite (Windows-Anmeldung oder Benutzername/Kennwort) |
| `/buero.html` | Büro-Oberfläche (Eingang, Alle, Erfassen, Stammdaten, Bestand, Berichte, Personen/PIN, Geräte mit QR-Code, Tickets) |
| `/konto.html` | Hinweis zur PIN, Download von App und Zertifikat |
| `/download/matapp.apk` | Android-App |
| `/download/matapp.cer` | Stammzertifikat des Servers |
| `/swagger`, `/openapi/v1.json` | API-Beschreibung |
