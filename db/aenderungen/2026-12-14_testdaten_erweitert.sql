-- =====================================================================
-- MatApp – zusätzliche Testdaten (fiktiv) für Usability-Test und Demo
-- Mehr Artikel mit Preisen und Lagerorten, ein drittes Projekt.
-- Mehrfach ausführbar (INSERT IGNORE über die eindeutigen Nummern).
-- Aufruf: mariadb -u root matapp < 2026-12-14_testdaten_erweitert.sql
-- =====================================================================
USE matapp;

INSERT IGNORE INTO lagerort (bezeichnung) VALUES
 ('Halle 1 / Regal A / Fach 1'), ('Halle 1 / Regal C / Fach 1'), ('Halle 2 / Plattenlager'),
 ('Halle 2 / Holzlager'), ('Werkzeugschrank 2');

INSERT IGNORE INTO kostenstelle (nummer, bezeichnung) VALUES ('KS-4300','Dachausbau');
INSERT IGNORE INTO projekt (projekt_nr, bezeichnung, baustelle_ort, kostenstelle_id, beginn)
 SELECT 'P-2026-038','Dachgaube Mehrfamilienhaus','Rüdesheim', id, '2026-12-07' FROM kostenstelle WHERE nummer='KS-4300';

UPDATE artikel SET einzelpreis = 18.90 WHERE artikel_nr = 'M-1001' AND einzelpreis IS NULL;
UPDATE artikel SET einzelpreis = 21.50 WHERE artikel_nr = 'M-1002' AND einzelpreis IS NULL;
UPDATE artikel SET einzelpreis = 389.00 WHERE artikel_nr = 'W-0001' AND einzelpreis IS NULL;

INSERT IGNORE INTO artikel (artikel_nr, bezeichnung, typ, einheit, lagerort_id, mindestbestand, einzelpreis)
SELECT x.nr, x.bez, x.typ, x.einh, l.id, x.minb, x.preis
FROM (
  SELECT 'M-1003' nr, 'Spanplattenschraube 5x60, Pak. 200' bez, 'MATERIAL' typ, 'Pak' einh, 'Halle 1 / Regal A / Fach 1' ort, 10 minb, 14.20 preis UNION ALL
  SELECT 'M-1004', 'Holzbauschraube 8x160, Pak. 50',      'MATERIAL', 'Pak', 'Halle 1 / Regal A / Fach 1', 5,  32.80 UNION ALL
  SELECT 'M-1010', 'Dachlatte 30x50, 4 m',                'MATERIAL', 'Stk', 'Halle 2 / Holzlager',        100, 2.95 UNION ALL
  SELECT 'M-1011', 'Konstruktionsvollholz 60x120, 5 m',   'MATERIAL', 'Stk', 'Halle 2 / Holzlager',        30, 24.60 UNION ALL
  SELECT 'M-1020', 'Gipskartonplatte 12,5 mm, 2000x1250', 'MATERIAL', 'Stk', 'Halle 2 / Plattenlager',     40,  7.80 UNION ALL
  SELECT 'M-1021', 'Dampfbremsfolie, Rolle 40 m²',        'MATERIAL', 'Rol', 'Halle 1 / Regal C / Fach 1', 4,  56.00 UNION ALL
  SELECT 'M-1022', 'Mineralwolle WLG 035, 120 mm',        'MATERIAL', 'Pak', 'Halle 1 / Regal C / Fach 1', 10, 41.30 UNION ALL
  SELECT 'M-1030', 'Montagekleber, Kartusche',            'MATERIAL', 'Stk', 'Halle 1 / Regal B / Fach 3', 20,  6.40 UNION ALL
  SELECT 'M-1031', 'Klebeband für Dampfbremse, 25 m',     'MATERIAL', 'Stk', 'Halle 1 / Regal C / Fach 1', 10,  9.90 UNION ALL
  SELECT 'W-0002', 'Akku-Schrauber 18 V',                 'WERKZEUG', 'Stk', 'Werkzeugschrank 1',          NULL, 249.00 UNION ALL
  SELECT 'W-0003', 'Kreuzlinienlaser',                    'WERKZEUG', 'Stk', 'Werkzeugschrank 2',          NULL, 319.00 UNION ALL
  SELECT 'W-0004', 'Tauchkreissäge mit Schiene',          'WERKZEUG', 'Stk', 'Werkzeugschrank 2',          NULL, 549.00
) x LEFT JOIN lagerort l ON l.bezeichnung = x.ort;

-- Anfangsbestand für die neuen Artikel (einmalig, nur wenn noch keine Buchung existiert)
INSERT INTO lagerbewegung (artikel_id, art, menge, gebucht_von)
SELECT a.id, 'ZUGANG',
       CASE WHEN a.typ = 'WERKZEUG' THEN 2 ELSE COALESCE(a.mindestbestand, 10) * 2 END,
       (SELECT id FROM benutzer WHERE ad_login = 'j.weber')
FROM artikel a
WHERE NOT EXISTS (SELECT 1 FROM lagerbewegung b WHERE b.artikel_id = a.id);

SELECT COUNT(*) AS artikel FROM artikel;
