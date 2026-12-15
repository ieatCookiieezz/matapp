-- =====================================================================
-- MatApp – Materialanforderung Holzbau Rheingau GmbH
-- Datenmodell (Entwurf A2) für MariaDB ab 10.11, empfohlen 12.3 LTS
-- Zweck : Tabellen, Beziehungen, Sicht v_bestand, Testdaten (fiktiv)
-- Aufruf: In HeidiSQL öffnen und komplett ausführen (F9)
--         oder: mariadb -u root -p < MatApp_Schema_MariaDB.sql
-- Autor : FIAE-Gruppe 4, Klasse 12BE15
-- Datum : 09.12.2026 (Stand: Profil + PIN am Wandtablet)
--         14.12.2026: PIN-Sperre in zwei Stufen, erfasst_von,
--                     Vier-Augen-Prüfung bei der Freigabe (A2 Kap. 4.2)
--         15.12.2026: Lager übernimmt Bestellungen (uebernommen_von),
--                     Zugangsanfragen vom Wandtablet (zugangsanfrage)
-- Hinweis: Alle Personen und Projekte sind frei erfunden.
-- =====================================================================

DROP DATABASE IF EXISTS matapp;
CREATE DATABASE matapp CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
USE matapp;

-- ---------------------------------------------------------------------
-- Benutzer und Rollen
-- Die Rollen kommen aus AD-Gruppen; die Tabelle spiegelt sie bei jeder
-- Anmeldung, damit Historie und Auswertungen Namen anzeigen können.
-- ---------------------------------------------------------------------
CREATE TABLE rolle (
    id            TINYINT UNSIGNED PRIMARY KEY,
    name          VARCHAR(20)  NOT NULL UNIQUE,      -- MONTEUR, BUERO, LAGER, GF, ADMIN
    ad_gruppe     VARCHAR(64)  NOT NULL UNIQUE       -- z. B. GG_MatApp_Monteur
) ENGINE=InnoDB;

CREATE TABLE benutzer (
    id            INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    ad_login      VARCHAR(64)  NOT NULL UNIQUE,      -- sAMAccountName, z. B. m.brenner
    anzeigename   VARCHAR(100) NOT NULL,
    aktiv         BOOLEAN      NOT NULL DEFAULT TRUE, -- false = ausgeschieden (Konto im AD gesperrt)
    letzte_anmeldung DATETIME  NULL,
    -- PIN für die Anmeldung am Wandtablet (Profil antippen + PIN).
    -- Gespeichert wird nur der Hash (z. B. PBKDF2/BCrypt), nie die PIN selbst.
    -- Sperre in zwei Stufen (A2 Kap. 4.2, A32), damit niemand Kollegen
    -- absichtlich dauerhaft aussperren kann:
    --   5 Fehlversuche  -> pin_gesperrt_bis = jetzt + 5 Minuten
    --   10 Fehlversuche -> pin_gesperrt = TRUE, Büro oder Admin entsperrt
    -- Erfolgreiche Anmeldung setzt pin_fehlversuche auf 0.
    pin_hash         VARCHAR(255) NULL,
    pin_fehlversuche TINYINT UNSIGNED NOT NULL DEFAULT 0,
    pin_gesperrt_bis DATETIME     NULL,
    pin_gesperrt     BOOLEAN      NOT NULL DEFAULT FALSE
) ENGINE=InnoDB;

CREATE TABLE benutzer_rolle (
    benutzer_id   INT UNSIGNED     NOT NULL,
    rolle_id      TINYINT UNSIGNED NOT NULL,
    PRIMARY KEY (benutzer_id, rolle_id),
    CONSTRAINT fk_br_benutzer FOREIGN KEY (benutzer_id) REFERENCES benutzer(id),
    CONSTRAINT fk_br_rolle    FOREIGN KEY (rolle_id)    REFERENCES rolle(id)
) ENGINE=InnoDB;

CREATE TABLE geraet (
    id            SMALLINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    bezeichnung   VARCHAR(50)  NOT NULL UNIQUE,      -- z. B. Wandtablet Versand 1
    typ           ENUM('HANDY','WANDTABLET','PC') NOT NULL,
    standort      VARCHAR(100) NULL,
    token_hash    CHAR(64)     NULL,                 -- Hash des Gerätetokens (Wandtablet einmalig registriert)
    registriert_am DATETIME    NULL,
    aktiv         BOOLEAN      NOT NULL DEFAULT TRUE, -- false = Gerät verloren/gesperrt
    letzter_kontakt DATETIME   NULL                  -- letzter erfolgreicher Sync
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- Stammdaten
-- ---------------------------------------------------------------------
CREATE TABLE kostenstelle (
    id            SMALLINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    nummer        VARCHAR(20)  NOT NULL UNIQUE,      -- Schema offen (O11)
    bezeichnung   VARCHAR(100) NOT NULL
) ENGINE=InnoDB;

CREATE TABLE projekt (
    id            INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    projekt_nr    VARCHAR(20)  NOT NULL UNIQUE,
    bezeichnung   VARCHAR(150) NOT NULL,             -- keine Kundennamen nötig (Datenminimierung)
    baustelle_ort VARCHAR(100) NOT NULL,             -- Ort statt GPS
    kostenstelle_id SMALLINT UNSIGNED NOT NULL,
    aktiv         BOOLEAN      NOT NULL DEFAULT TRUE,
    beginn        DATE         NULL,
    ende          DATE         NULL,
    CONSTRAINT fk_projekt_ks FOREIGN KEY (kostenstelle_id) REFERENCES kostenstelle(id)
) ENGINE=InnoDB;

CREATE TABLE lagerort (
    id            SMALLINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    bezeichnung   VARCHAR(50)  NOT NULL UNIQUE       -- z. B. Halle 1 / Regal B / Fach 3
) ENGINE=InnoDB;

CREATE TABLE artikel (
    id            INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    artikel_nr    VARCHAR(30)  NOT NULL UNIQUE,
    bezeichnung   VARCHAR(150) NOT NULL,
    typ           ENUM('MATERIAL','WERKZEUG') NOT NULL,
    einheit       VARCHAR(10)  NOT NULL,             -- Stk, m, m², Pak
    lagerort_id   SMALLINT UNSIGNED NULL,
    mindestbestand DECIMAL(10,2) NULL,
    einzelpreis   DECIMAL(10,2) NULL,                -- nur Büro/GF sichtbar, offen (FK D7)
    aktiv         BOOLEAN      NOT NULL DEFAULT TRUE,
    geaendert_am  DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    CONSTRAINT fk_artikel_lagerort FOREIGN KEY (lagerort_id) REFERENCES lagerort(id),
    FULLTEXT INDEX ft_artikel_suche (bezeichnung, artikel_nr)
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- Bewegungsdaten: Anforderung
-- Die ID (UUID) erzeugt die App schon offline. Sendet sie dieselbe
-- Anforderung zweimal, erkennt der Server sie an der ID (Idempotenz).
-- ---------------------------------------------------------------------
CREATE TABLE anforderung (
    id              UUID         PRIMARY KEY,
    anforderung_nr  INT UNSIGNED NOT NULL AUTO_INCREMENT UNIQUE, -- lesbare Nummer für alle
    projekt_id      INT UNSIGNED NULL,               -- Monteur wählt vor, Büro bestätigt
    angefordert_von INT UNSIGNED NOT NULL,           -- für wen (Monteur)
    erfasst_von     INT UNSIGNED NULL,               -- NULL = selbst; sonst Büro, das z. B. nach Anruf erfasst hat
    erstellt_am     DATETIME     NOT NULL,           -- Zeit auf dem Handy (auch offline)
    eingegangen_am  DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP, -- Zeit am Server
    benoetigt_bis   DATE         NULL,
    dringlichkeit   ENUM('NORMAL','EILIG') NOT NULL DEFAULT 'NORMAL',
    status          ENUM('ANGEFORDERT','RUECKFRAGE','FREIGEGEBEN','ABGELEHNT',
                         'GEPACKT','GELIEFERT','ABGESCHLOSSEN','STORNIERT')
                    NOT NULL DEFAULT 'ANGEFORDERT',
    bemerkung       VARCHAR(500) NULL,
    freigegeben_von INT UNSIGNED NULL,
    freigegeben_am  DATETIME     NULL,
    uebernommen_von INT UNSIGNED NULL,               -- Lagerist hat die Bestellung übernommen (»Zu packen«)
    uebernommen_am  DATETIME     NULL,
    begruendung     VARCHAR(500) NULL,               -- Ablehnung oder Stornierung
    version         INT UNSIGNED NOT NULL DEFAULT 1, -- optimistische Sperre (HTTP 409)
    CONSTRAINT fk_anf_projekt  FOREIGN KEY (projekt_id)      REFERENCES projekt(id),
    CONSTRAINT fk_anf_von      FOREIGN KEY (angefordert_von) REFERENCES benutzer(id),
    CONSTRAINT fk_anf_erfasst  FOREIGN KEY (erfasst_von)     REFERENCES benutzer(id),
    CONSTRAINT fk_anf_freigabe FOREIGN KEY (freigegeben_von) REFERENCES benutzer(id),
    CONSTRAINT fk_anf_uebernommen FOREIGN KEY (uebernommen_von) REFERENCES benutzer(id),
    -- Vier-Augen-Prinzip (A2 Kap. 4.2, A31): Wer angefordert oder erfasst hat,
    -- darf nicht freigeben. Die API prüft das zuerst; die Datenbank ist die
    -- zweite Sicherung, falls die API einen Fehler hat.
    CONSTRAINT ck_anf_vier_augen CHECK (
        freigegeben_von IS NULL
        OR (freigegeben_von <> angefordert_von
            AND (erfasst_von IS NULL OR freigegeben_von <> erfasst_von))),
    INDEX ix_anf_status (status, benoetigt_bis)
) ENGINE=InnoDB;

-- Zugangsanfragen (Tickets): Wer am Wandtablet noch kein Profil hat,
-- fragt den Zugang beim Administrator an.
CREATE TABLE zugangsanfrage (
    id            INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    name          VARCHAR(100) NOT NULL,
    rolle_wunsch  ENUM('MONTEUR','LAGER') NULL,
    nachricht     VARCHAR(500) NULL,
    geraet_id     SMALLINT UNSIGNED NULL,
    erstellt_am   DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    status        ENUM('OFFEN','ERLEDIGT','ABGELEHNT') NOT NULL DEFAULT 'OFFEN',
    erledigt_von  INT UNSIGNED NULL,
    erledigt_am   DATETIME     NULL,
    antwort       VARCHAR(500) NULL,
    CONSTRAINT fk_za_geraet  FOREIGN KEY (geraet_id)    REFERENCES geraet(id),
    CONSTRAINT fk_za_admin   FOREIGN KEY (erledigt_von) REFERENCES benutzer(id),
    INDEX ix_za_status (status, erstellt_am)
) ENGINE=InnoDB;

CREATE TABLE anforderung_position (
    id              INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    anforderung_id  UUID         NOT NULL,
    position_nr     TINYINT UNSIGNED NOT NULL,
    artikel_id      INT UNSIGNED NULL,               -- NULL = Freitext (Artikel fehlt in der Liste)
    freitext        VARCHAR(200) NULL,
    menge           DECIMAL(10,2) NOT NULL,
    menge_gepackt   DECIMAL(10,2) NULL,              -- für Teillieferungen (O21)
    UNIQUE KEY uq_pos (anforderung_id, position_nr),
    CONSTRAINT fk_pos_anf     FOREIGN KEY (anforderung_id) REFERENCES anforderung(id),
    CONSTRAINT fk_pos_artikel FOREIGN KEY (artikel_id)     REFERENCES artikel(id),
    CONSTRAINT ck_pos_artikel_oder_text CHECK (artikel_id IS NOT NULL OR freitext IS NOT NULL),
    CONSTRAINT ck_pos_menge   CHECK (menge > 0)
) ENGINE=InnoDB;

CREATE TABLE foto (
    id              UUID         PRIMARY KEY,        -- von der App erzeugt
    anforderung_id  UUID         NOT NULL,
    dateipfad       VARCHAR(255) NOT NULL,           -- relativ zur Fotoablage
    sha256          CHAR(64)     NOT NULL,           -- erkennt unvollständige Uploads
    groesse_bytes   INT UNSIGNED NOT NULL,
    aufgenommen_am  DATETIME     NOT NULL,
    hochgeladen_am  DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_foto_anf FOREIGN KEY (anforderung_id) REFERENCES anforderung(id)
) ENGINE=InnoDB;

-- Änderungsverlauf: jeder Statuswechsel mit Person, Zeit und Gerät
CREATE TABLE status_historie (
    id              BIGINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    anforderung_id  UUID         NOT NULL,
    alter_status    VARCHAR(20)  NULL,               -- NULL beim Anlegen
    neuer_status    VARCHAR(20)  NOT NULL,
    geaendert_von   INT UNSIGNED NOT NULL,
    geraet_id       SMALLINT UNSIGNED NULL,
    geaendert_am    DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    kommentar       VARCHAR(500) NULL,
    CONSTRAINT fk_hist_anf      FOREIGN KEY (anforderung_id) REFERENCES anforderung(id),
    CONSTRAINT fk_hist_benutzer FOREIGN KEY (geaendert_von)  REFERENCES benutzer(id),
    CONSTRAINT fk_hist_geraet   FOREIGN KEY (geraet_id)      REFERENCES geraet(id),
    INDEX ix_hist_anf (anforderung_id, geaendert_am)
) ENGINE=InnoDB;

-- Rückfragen und Kommentare statt WhatsApp (FK D9)
CREATE TABLE nachricht (
    id              BIGINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    anforderung_id  UUID         NOT NULL,
    verfasser_id    INT UNSIGNED NOT NULL,
    text            VARCHAR(1000) NOT NULL,
    erstellt_am     DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_nachr_anf FOREIGN KEY (anforderung_id) REFERENCES anforderung(id),
    CONSTRAINT fk_nachr_von FOREIGN KEY (verfasser_id)   REFERENCES benutzer(id)
) ENGINE=InnoDB;

-- Buchungen: Lagerbewegungen; der Bestand ist die Summe (Ausbaustufe, FK D2)
CREATE TABLE lagerbewegung (
    id              BIGINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    artikel_id      INT UNSIGNED NOT NULL,
    position_id     INT UNSIGNED NULL,               -- gesetzt, wenn für eine Anforderung gepackt
    art             ENUM('ZUGANG','ABGANG','RUECKGABE','KORREKTUR') NOT NULL,
    menge           DECIMAL(10,2) NOT NULL,          -- Abgang negativ
    gebucht_von     INT UNSIGNED NOT NULL,
    gebucht_am      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_bew_artikel  FOREIGN KEY (artikel_id)  REFERENCES artikel(id),
    CONSTRAINT fk_bew_position FOREIGN KEY (position_id) REFERENCES anforderung_position(id),
    CONSTRAINT fk_bew_benutzer FOREIGN KEY (gebucht_von) REFERENCES benutzer(id)
) ENGINE=InnoDB;

CREATE VIEW v_bestand AS
SELECT a.id AS artikel_id, a.artikel_nr, a.bezeichnung, a.einheit,
       l.bezeichnung AS lagerort,
       COALESCE(SUM(b.menge), 0) AS bestand,
       a.mindestbestand
FROM artikel a
LEFT JOIN lagerort l      ON l.id = a.lagerort_id
LEFT JOIN lagerbewegung b ON b.artikel_id = a.id
GROUP BY a.id, a.artikel_nr, a.bezeichnung, a.einheit, l.bezeichnung, a.mindestbestand;

-- Packliste für das Wandtablet: freigegebene Anforderungen mit Lagerort
CREATE VIEW v_packliste AS
SELECT an.anforderung_nr, an.benoetigt_bis, an.dringlichkeit,
       p.projekt_nr, p.baustelle_ort,
       pos.position_nr, COALESCE(ar.bezeichnung, pos.freitext) AS artikel,
       pos.menge, ar.einheit, lo.bezeichnung AS lagerort
FROM anforderung an
JOIN anforderung_position pos ON pos.anforderung_id = an.id
LEFT JOIN projekt  p  ON p.id  = an.projekt_id
LEFT JOIN artikel  ar ON ar.id = pos.artikel_id
LEFT JOIN lagerort lo ON lo.id = ar.lagerort_id
WHERE an.status = 'FREIGEGEBEN'
ORDER BY an.dringlichkeit DESC, an.benoetigt_bis, an.anforderung_nr, pos.position_nr;

-- ---------------------------------------------------------------------
-- Datenbank-Konten (Prinzip der geringsten Rechte)
-- Kennwörter hier nur Platzhalter – echte Werte setzen die FISI,
-- sie stehen nie im Quellcode-Repository.
-- ---------------------------------------------------------------------
CREATE OR REPLACE USER 'matapp_api'@'localhost'    IDENTIFIED BY 'BITTE_AENDERN_1';
CREATE OR REPLACE USER 'matapp_report'@'localhost' IDENTIFIED BY 'BITTE_AENDERN_2';
GRANT SELECT, INSERT, UPDATE ON matapp.* TO 'matapp_api'@'localhost';   -- kein DELETE, kein DROP
GRANT SELECT ON matapp.* TO 'matapp_report'@'localhost';

-- ---------------------------------------------------------------------
-- Testdaten (fiktiv)
-- ---------------------------------------------------------------------
INSERT INTO rolle VALUES
 (1,'MONTEUR','GG_MatApp_Monteur'), (2,'BUERO','GG_MatApp_Buero'),
 (3,'LAGER','GG_MatApp_Lager'),     (4,'GF','GG_MatApp_GF'), (5,'ADMIN','GG_MatApp_Admin');

INSERT INTO benutzer (ad_login, anzeigename) VALUES
 ('m.brenner','Markus Brenner'), ('s.kraus','Sabine Kraus'),
 ('j.weber','Jonas Weber'),      ('t.albrecht','Thomas Albrecht');
INSERT INTO benutzer_rolle VALUES (1,1),(2,2),(3,3),(4,4),(4,2);

INSERT INTO geraet (bezeichnung, typ, standort) VALUES
 ('Handy Brenner','HANDY',NULL), ('Wandtablet Versand 1','WANDTABLET','Halle 1, Versand');

INSERT INTO kostenstelle (nummer, bezeichnung) VALUES
 ('KS-4100','Innenausbau'), ('KS-4200','Treppenbau');
INSERT INTO projekt (projekt_nr, bezeichnung, baustelle_ort, kostenstelle_id, beginn) VALUES
 ('P-2026-031','Dachausbau Einfamilienhaus','Eltville',1,'2026-11-02'),
 ('P-2026-034','Holztreppe Praxis','Geisenheim',2,'2026-11-23');

INSERT INTO lagerort (bezeichnung) VALUES ('Halle 1 / Regal A / Fach 2'), ('Halle 1 / Regal B / Fach 3'), ('Werkzeugschrank 1');
INSERT INTO artikel (artikel_nr, bezeichnung, typ, einheit, lagerort_id, mindestbestand) VALUES
 ('M-1001','Spanplattenschraube 4x40, Pak. 500','MATERIAL','Pak',1,10),
 ('M-1002','OSB-Platte 18 mm, 2500x1250','MATERIAL','Stk',2,20),
 ('W-0001','Akku-Kappsäge','WERKZEUG','Stk',3,NULL);

INSERT INTO lagerbewegung (artikel_id, art, menge, gebucht_von) VALUES
 (1,'ZUGANG',40,3), (2,'ZUGANG',60,3), (3,'ZUGANG',2,3);

-- Eine Anforderung vom Handy, freigegeben vom Büro
SET @a1 = UUID();
INSERT INTO anforderung (id, projekt_id, angefordert_von, erstellt_am, benoetigt_bis, status, freigegeben_von, freigegeben_am)
VALUES (@a1, 1, 1, '2026-12-09 07:12:00', '2026-12-10', 'FREIGEGEBEN', 2, '2026-12-09 07:30:00');
INSERT INTO anforderung_position (anforderung_id, position_nr, artikel_id, menge) VALUES
 (@a1, 1, 1, 2), (@a1, 2, 2, 12);
INSERT INTO foto (id, anforderung_id, dateipfad, sha256, groesse_bytes, aufgenommen_am)
VALUES (UUID(), @a1, '2026/12/beispiel.jpg', REPEAT('0',64), 1450000, '2026-12-09 07:11:00');
INSERT INTO status_historie (anforderung_id, alter_status, neuer_status, geaendert_von, geraet_id, geaendert_am) VALUES
 (@a1, NULL, 'ANGEFORDERT', 1, 1, '2026-12-09 07:13:00'),
 (@a1, 'ANGEFORDERT', 'FREIGEGEBEN', 2, NULL, '2026-12-09 07:30:00');

-- Kontrolle
SELECT * FROM v_packliste;
SELECT * FROM v_bestand;
