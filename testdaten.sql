-- Testdaten für Ildensang II - Grimmd
-- Event-ID:            8eae4cf6-ba1e-4ae8-8511-97b90c23ea56
-- Spieler Hütte (€120): 8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8
-- Spieler Zelt  (€90):  742434e4-5de9-4f62-9c9f-b7fc20fdb8a7
-- NSC Hütte     (€60):  df207ae4-1bc7-4cd9-961c-47004825e354
-- NSC Zelt      (€25):  d2ead94b-a72a-4f32-a917-ea2759834a06
--
-- Ausführen (Testsystem): docker exec -i larp-art-test-postgres-1 psql -U larp_art -d larp_art < testdaten.sql

INSERT INTO "Registrations" (
  "Id", "EventId", "FirstName", "LastName", "Email", "Address", "BirthDate",
  "ParticipantCategoryId", "AgbAccepted",
  "CharacterName", "CharacterGroup", "CharacterType", "CharacterDescription",
  "AssignedGroup", "AssignedRoom", "PaidAmount",
  "Status", "CryptCode", "TicketNumber", "CheckedIn", "CreatedAt"
) VALUES

-- ── Spieler Hütte ─────────────────────────────────────────────────────────────

('a1000001-0000-0000-0000-000000000001',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Anna','Bergmann','anna.bergmann@example.de','Hauptstraße 12, 50667 Köln','1992-03-14',
 '8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8', true,
 'Ciri von Cintra','Nilfgaard','Spieler','Ashen-haired lion cub, trained witcher of the School of the Wolf',
 'Nilfgaard','Hütte 3 / Bett 2', 120.00,
 'Paid', 'crypt001', 1, false, '2026-12-01 10:00:00Z'),

('a1000002-0000-0000-0000-000000000002',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Markus','Schreiber','m.schreiber@example.de','Gartenweg 5, 80331 München','1988-07-22',
 '8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8', true,
 'Geralt von Riva','Witcher','Spieler','Der weiße Wolf. Schlichtet Konflikte, trinkt Dekokt.',
 'Witcher','Hütte 1 / Bett 1', 120.00,
 'Paid', 'crypt002', 2, false, '2026-12-01 11:00:00Z'),

('a1000003-0000-0000-0000-000000000003',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Lisa','Hoffmann','lisa.h@example.de','Schillerstraße 8, 10115 Berlin','1995-11-30',
 '8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8', true,
 'Yennefer von Vengerberg','Mages','Spieler','Magierin des Bans von Thanedd, bekannt für ihre Sturheit.',
 'Mages','Hütte 2 / Bett 1', null,
 'Confirmed', 'crypt003', 3, false, '2026-12-02 09:00:00Z'),

('a1000004-0000-0000-0000-000000000004',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Stefan','Wagner','s.wagner@example.de','Beethovenallee 22, 53173 Bonn','1990-05-17',
 '8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8', true,
 'Rittersporn','Bards','Spieler','Barde, Dichter, Freund des weißen Wolfs. Immer eine Ballade parat.',
 'Bards','Hütte 2 / Bett 2', null,
 'Confirmed', 'crypt004', 4, false, '2026-12-02 14:00:00Z'),

('a1000005-0000-0000-0000-000000000005',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Julia','Bauer','julia.bauer@example.de','Mozartstraße 3, 70173 Stuttgart','1993-08-09',
 '8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8', true,
 'Triss Merigold','Mages','Spieler','Meisterzauberin aus Maribor, Vertraute Geralts.',
 'Mages','Hütte 2 / Bett 3', null,
 'Confirmed', 'crypt005', 5, false, '2026-12-03 10:30:00Z'),

('a1000006-0000-0000-0000-000000000006',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Thomas','Müller','t.mueller@example.de','Ringstraße 44, 04109 Leipzig','1987-02-28',
 '8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8', true,
 null, null, null, null, null, null, null,
 'Pending', 'crypt006', null, false, '2026-12-05 08:15:00Z'),

('a1000007-0000-0000-0000-000000000007',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Sarah','Fischer','s.fischer@example.de','Lindenweg 19, 90403 Nürnberg','1997-06-12',
 '8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8', true,
 null, null, null, null, null, null, null,
 'Pending', 'crypt007', null, false, '2026-12-06 16:45:00Z'),

('a1000008-0000-0000-0000-000000000008',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Michael','Weber','m.weber@example.de','Alte Straße 7, 28195 Bremen','1985-09-03',
 '8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8', true,
 null, null, null, null, null, null, null,
 'Waitlisted', 'crypt008', null, false, '2026-12-08 12:00:00Z'),

('a1000009-0000-0000-0000-000000000009',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Katharina','Kraus','k.kraus@example.de','Kirchplatz 2, 40213 Düsseldorf','1994-12-24',
 '8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8', true,
 null, null, null, null, null, null, null,
 'Waitlisted', 'crypt009', null, false, '2026-12-09 09:30:00Z'),

('a1000010-0000-0000-0000-000000000010',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Andreas','Zimmermann','a.zimmer@example.de','Rosenweg 31, 22041 Hamburg','1991-04-15',
 '8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8', true,
 'Lambert','Witcher','Spieler','Sarkasmusspezialist der Schule des Wolfes.',
 'Witcher','Hütte 1 / Bett 2', 60.00,
 'PartialPayment', 'crypt010', 6, false, '2026-12-04 11:00:00Z'),

('a1000011-0000-0000-0000-000000000011',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Petra','Schulz','petra.schulz@example.de','Brunnenstraße 55, 50823 Köln','1989-10-07',
 '8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8', true,
 null, null, null, null, null, null, null,
 'Cancelled', 'crypt011', null, false, '2026-12-03 17:00:00Z'),

('a1000012-0000-0000-0000-000000000012',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Hendrik','Klein','h.klein@example.de','Eichenallee 9, 60313 Frankfurt','1996-01-19',
 '8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8', true,
 'Eskel','Witcher','Spieler','Stiller Hexer der Schule des Wolfes, Geralts Bruder.',
 'Witcher','Hütte 1 / Bett 3', null,
 'Confirmed', 'crypt012', 7, false, '2026-12-04 15:20:00Z'),

-- ── Spieler Zelt ──────────────────────────────────────────────────────────────

('a2000001-0000-0000-0000-000000000001',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Felix','Braun','felix.braun@example.de','Waldstraße 14, 79098 Freiburg','1993-05-28',
 '742434e4-5de9-4f62-9c9f-b7fc20fdb8a7', true,
 'Coën von Poviss','Witcher','Spieler','Hexer der Schule des Bären, ruhiger Charakter.',
 'Witcher','Zeltplatz A3', 90.00,
 'Paid', 'crypt101', 8, false, '2026-12-02 10:00:00Z'),

('a2000002-0000-0000-0000-000000000002',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Maria','Sommer','m.sommer@example.de','Bergstraße 3, 70192 Stuttgart','1991-08-14',
 '742434e4-5de9-4f62-9c9f-b7fc20fdb8a7', true,
 'Fringilla Vigo','Nilfgaard','Spieler','Magierin im Dienst des Imperiums.',
 'Nilfgaard','Zeltplatz B1', null,
 'Confirmed', 'crypt102', 9, false, '2026-12-03 13:00:00Z'),

('a2000003-0000-0000-0000-000000000003',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Jan','Richter','j.richter@example.de','Mühlenweg 6, 50858 Köln','1998-03-05',
 '742434e4-5de9-4f62-9c9f-b7fc20fdb8a7', true,
 null, null, null, null, null, null, null,
 'Pending', 'crypt103', null, false, '2026-12-07 10:00:00Z'),

('a2000004-0000-0000-0000-000000000004',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Claudia','Wolf','c.wolf@example.de','Tulpenweg 21, 30159 Hannover','1986-11-11',
 '742434e4-5de9-4f62-9c9f-b7fc20fdb8a7', true,
 null, null, null, null, null, null, null,
 'Cancelled', 'crypt104', null, false, '2026-12-05 09:00:00Z'),

('a2000005-0000-0000-0000-000000000005',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Tobias','Lange','t.lange@example.de','Fichtenweg 8, 01067 Dresden','1994-07-30',
 '742434e4-5de9-4f62-9c9f-b7fc20fdb8a7', true,
 null, null, null, null, null, null, null,
 'Waitlisted', 'crypt105', null, false, '2026-12-09 11:30:00Z'),

('a2000006-0000-0000-0000-000000000006',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Nina','Schwarz','n.schwarz@example.de','Kastanienallee 3, 10435 Berlin','1995-02-18',
 '742434e4-5de9-4f62-9c9f-b7fc20fdb8a7', true,
 'Milva','Freie Völker','Spieler','Bogenschützin aus der Brokilon-Region.',
 null, 'Zeltplatz B2', 45.00,
 'PartialPayment', 'crypt106', 10, false, '2026-12-04 14:00:00Z'),

-- ── NSC Hütte ─────────────────────────────────────────────────────────────────

('a3000001-0000-0000-0000-000000000001',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Rolf','Huber','rolf.huber@example.de','Kirchgasse 4, 97070 Würzburg','1983-06-06',
 'df207ae4-1bc7-4cd9-961c-47004825e354', true,
 'Dettlaff van der Eretein','Hochvampire','NSC','Hochvampir, dient der Orga als Hauptantagonist.',
 'NSC-Orga','Hütte 7 / Bett 1', 60.00,
 'Paid', 'crypt201', 11, false, '2026-12-01 12:00:00Z'),

('a3000002-0000-0000-0000-000000000002',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Sabine','Koch','s.koch@example.de','Dorfstraße 17, 69115 Heidelberg','1990-09-23',
 'df207ae4-1bc7-4cd9-961c-47004825e354', true,
 'Wirt von Thalbach','Zivilisten','NSC','Betreibt die Taverne, Informationslieferant für Spieler.',
 'NSC-Zivilisten','Hütte 7 / Bett 2', null,
 'Confirmed', 'crypt202', 12, false, '2026-12-02 16:00:00Z'),

('a3000003-0000-0000-0000-000000000003',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Werner','Neumann','w.neumann@example.de','Bahnhofstraße 2, 45127 Essen','1979-12-01',
 'df207ae4-1bc7-4cd9-961c-47004825e354', true,
 null, null, null, null, null, null, null,
 'Pending', 'crypt203', null, false, '2026-12-08 08:00:00Z'),

('a3000004-0000-0000-0000-000000000004',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Brigitte','Vogel','b.vogel@example.de','Ulmenstraße 9, 44135 Dortmund','1992-04-04',
 'df207ae4-1bc7-4cd9-961c-47004825e354', true,
 'Händlerin Agda','Zivilisten','NSC','Reisende Händlerin mit Kontakt zu den Rebellen.',
 'NSC-Zivilisten','Hütte 7 / Bett 3', null,
 'Confirmed', 'crypt204', 13, false, '2026-12-03 11:00:00Z'),

('a3000005-0000-0000-0000-000000000005',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Klaus','Fuchs','k.fuchs@example.de','Tannenweg 33, 76131 Karlsruhe','1988-08-19',
 'df207ae4-1bc7-4cd9-961c-47004825e354', true,
 null, null, null, null, null, null, null,
 'Waitlisted', 'crypt205', null, false, '2026-12-10 10:00:00Z'),

-- ── NSC Zelt ──────────────────────────────────────────────────────────────────

('a4000001-0000-0000-0000-000000000001',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Dieter','Braun','d.braun@example.de','Ahornweg 6, 66111 Saarbrücken','1981-03-17',
 'd2ead94b-a72a-4f32-a917-ea2759834a06', true,
 'Bandit Anführer','Banditen','NSC','Leitet die Räuberbande im Wald.',
 'NSC-Feinde','Zeltplatz C1', 25.00,
 'Paid', 'crypt301', 14, false, '2026-12-02 13:00:00Z'),

('a4000002-0000-0000-0000-000000000002',
 '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56',
 'Monika','Lehmann','m.lehmann@example.de','Birkenstraße 11, 39104 Magdeburg','1993-10-20',
 'd2ead94b-a72a-4f32-a917-ea2759834a06', true,
 'Dorfheilerin','Zivilisten','NSC','Kräuterkundige, behandelt Verwundete in Thalbach.',
 'NSC-Zivilisten','Zeltplatz C2', null,
 'Confirmed', 'crypt302', 15, false, '2026-12-03 15:30:00Z');
