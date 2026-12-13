-- =====================================================================
-- MatApp – Änderung vom 14.12.2026
-- Für eine Datenbank, die mit dem Schema vom 09.12.2026 angelegt wurde.
-- Neu angelegte Datenbanken brauchen dieses Skript nicht: Das
-- Gesamtskript MatApp_Schema_MariaDB.sql enthält die Änderung schon.
--
-- Inhalt (A2 Kap. 4.2):
--   1. PIN-Sperre in zwei Stufen: Spalte benutzer.pin_gesperrt_bis (A32)
--   2. Spalte anforderung.erfasst_von (Büro erfasst für einen Monteur)
--   3. Vier-Augen-Prüfung bei der Freigabe (A31)
--
-- Aufruf: in HeidiSQL als root öffnen und komplett ausführen (F9).
-- Mehrfach ausführbar: Vorhandenes wird übersprungen.
-- =====================================================================
USE matapp;

ALTER TABLE benutzer
    ADD COLUMN IF NOT EXISTS pin_gesperrt_bis DATETIME NULL AFTER pin_fehlversuche;

ALTER TABLE anforderung
    ADD COLUMN IF NOT EXISTS erfasst_von INT UNSIGNED NULL AFTER angefordert_von;

ALTER TABLE anforderung
    ADD CONSTRAINT fk_anf_erfasst
        FOREIGN KEY IF NOT EXISTS fk_anf_erfasst (erfasst_von) REFERENCES benutzer(id);

-- Schlägt fehl, falls es schon eine Selbst-Freigabe gibt. Dann erst mit
--   SELECT anforderung_nr FROM anforderung
--   WHERE freigegeben_von = angefordert_von OR freigegeben_von = erfasst_von;
-- die betroffenen Anforderungen prüfen.
ALTER TABLE anforderung
    ADD CONSTRAINT IF NOT EXISTS ck_anf_vier_augen CHECK (
        freigegeben_von IS NULL
        OR (freigegeben_von <> angefordert_von
            AND (erfasst_von IS NULL OR freigegeben_von <> erfasst_von)));

-- Kontrolle
SELECT COLUMN_NAME, COLUMN_TYPE FROM information_schema.COLUMNS
 WHERE TABLE_SCHEMA = 'matapp'
   AND COLUMN_NAME IN ('pin_gesperrt_bis', 'erfasst_von');
SELECT CONSTRAINT_NAME FROM information_schema.TABLE_CONSTRAINTS
 WHERE TABLE_SCHEMA = 'matapp'
   AND CONSTRAINT_NAME IN ('fk_anf_erfasst', 'ck_anf_vier_augen');
