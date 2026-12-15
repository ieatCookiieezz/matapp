-- =====================================================================
-- MatApp – Änderung vom 15.12.2026
-- Für eine Datenbank mit dem Stand vom 14.12.2026.
-- Neu angelegte Datenbanken brauchen dieses Skript nicht: Das
-- Gesamtskript MatApp_Schema_MariaDB.sql enthält die Änderung schon.
--
-- Inhalt:
--   1. Lager-Sicht »Bestellungen«: Freigegebene Anforderungen übernimmt
--      ein Lagerist (anforderung.uebernommen_von/_am). Erst dann stehen
--      sie bei ihm unter »Zu packen«. Der Status bleibt FREIGEGEBEN.
--   2. Zugangsanfragen (Tickets): Wer am Wandtablet noch kein Profil hat,
--      fragt den Zugang beim Administrator an.
--
-- Aufruf: in HeidiSQL als root öffnen und komplett ausführen (F9).
-- Mehrfach ausführbar: Vorhandenes wird übersprungen.
-- =====================================================================
USE matapp;

ALTER TABLE anforderung
    ADD COLUMN IF NOT EXISTS uebernommen_von INT UNSIGNED NULL AFTER freigegeben_am,
    ADD COLUMN IF NOT EXISTS uebernommen_am  DATETIME     NULL AFTER uebernommen_von;

ALTER TABLE anforderung
    ADD CONSTRAINT fk_anf_uebernommen
        FOREIGN KEY IF NOT EXISTS fk_anf_uebernommen (uebernommen_von) REFERENCES benutzer(id);

CREATE TABLE IF NOT EXISTS zugangsanfrage (
    id            INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    name          VARCHAR(100) NOT NULL,              -- wie die Person heißt
    rolle_wunsch  ENUM('MONTEUR','LAGER') NULL,       -- wofür sie das Tablet braucht
    nachricht     VARCHAR(500) NULL,
    geraet_id     SMALLINT UNSIGNED NULL,             -- an welchem Wandtablet angefragt
    erstellt_am   DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    status        ENUM('OFFEN','ERLEDIGT','ABGELEHNT') NOT NULL DEFAULT 'OFFEN',
    erledigt_von  INT UNSIGNED NULL,
    erledigt_am   DATETIME     NULL,
    antwort       VARCHAR(500) NULL,
    CONSTRAINT fk_za_geraet  FOREIGN KEY (geraet_id)    REFERENCES geraet(id),
    CONSTRAINT fk_za_admin   FOREIGN KEY (erledigt_von) REFERENCES benutzer(id),
    INDEX ix_za_status (status, erstellt_am)
) ENGINE=InnoDB;

-- Kontrolle
SELECT COLUMN_NAME, COLUMN_TYPE FROM information_schema.COLUMNS
 WHERE TABLE_SCHEMA = 'matapp' AND TABLE_NAME = 'anforderung'
   AND COLUMN_NAME IN ('uebernommen_von', 'uebernommen_am');
SELECT COUNT(*) AS zugangsanfragen FROM zugangsanfrage;
