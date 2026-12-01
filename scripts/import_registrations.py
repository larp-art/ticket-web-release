#!/usr/bin/env python3
"""
CSV-Import: Alte Anmeldungen -> LarpArt Registrations SQL

Usage:
    python import_registrations.py <csv-datei> > import.sql
    python import_registrations.py <csv-datei> | ssh user@dein-db-server \
        "docker exec -i larp-art-postgres-1 psql -U larp_art"
"""

import csv
import uuid
import sys
from datetime import datetime
from typing import Optional, Tuple, List

EVENT_ID   = '8eae4cf6-ba1e-4ae8-8511-97b90c23ea56'
SC_HUETTE  = '8ccc21c9-a2ef-4b84-ae07-f6201d3d13c8'
SC_ZELT    = '742434e4-5de9-4f62-9c9f-b7fc20fdb8a7'
NSC_HUETTE = 'df207ae4-1bc7-4cd9-961c-47004825e354'
NSC_ZELT   = 'd2ead94b-a72a-4f32-a917-ea2759834a06'


def get_category(ticketart: str, unterkunft: str) -> str:
    is_nsc  = ticketart.strip().upper() == 'NSC'
    is_zelt = 'ZELT' in unterkunft.strip().upper()
    if is_nsc:
        return NSC_ZELT if is_zelt else NSC_HUETTE
    return SC_ZELT if is_zelt else SC_HUETTE


def split_name(full: str) -> Tuple[str, str]:
    parts = full.strip().split()
    if len(parts) <= 1:
        return full.strip(), ''
    return ' '.join(parts[:-1]), parts[-1]


def get_status(bestaetigt: str, bezahlt: str, orga: str) -> str:
    if 'storno' in orga.lower():
        return 'Cancelled'
    b = bezahlt.strip().upper()
    if b == 'X':
        return 'Paid'
    if b == 'I':
        return 'PartialPayment'
    if bestaetigt.strip().lower() == 'x':
        return 'Confirmed'
    return 'Pending'


def esc(val: Optional[str]) -> str:
    if not val:
        return 'NULL'
    return "'" + str(val).replace("'", "''") + "'"


def parse_date(s: str) -> str:
    try:
        return datetime.strptime(s.strip(), '%Y-%m-%d').strftime('%Y-%m-%d')
    except Exception:
        return '1900-01-01'


def find_col(headers: List[str], *candidates: str) -> Optional[str]:
    for c in candidates:
        for h in headers:
            if h.strip().lower() == c.lower():
                return h
    return None


def open_csv(path: str):
    for enc in ('utf-8-sig', 'utf-8', 'cp1252', 'latin-1'):
        try:
            f = open(path, encoding=enc, newline='')
            reader = csv.DictReader(f)
            headers = reader.fieldnames or []
            if headers:
                print(f"-- Encoding: {enc}", file=sys.stderr)
                return reader, headers, f
            f.close()
        except Exception:
            pass
    raise RuntimeError("CSV konnte nicht gelesen werden")


if len(sys.argv) < 2:
    print("Usage: python import_registrations.py <csv-datei>", file=sys.stderr)
    sys.exit(1)

reader, headers, fh = open_csv(sys.argv[1])

col_bestaetigt = find_col(headers, 'Bestätigt', 'BestÃ¤tigt', 'Bestaetigt', 'bestätigt')
col_bezahlt    = find_col(headers, 'Bezahlt', 'bezahlt')

if not col_bestaetigt:
    print(f"-- WARNUNG: Spalte 'Bestätigt' nicht gefunden. Verfügbare Spalten: {headers}", file=sys.stderr)
    col_bestaetigt = 'Bestätigt'
if not col_bezahlt:
    print(f"-- WARNUNG: Spalte 'Bezahlt' nicht gefunden.", file=sys.stderr)
    col_bezahlt = 'Bezahlt'

count = 0
print("BEGIN;")
for row in reader:
    name = row.get('Name', '').strip()
    if not name:
        continue

    first, last        = split_name(name)
    email              = row.get('Email', '').strip()
    address            = row.get('Adresse', '').strip()
    birthday           = parse_date(row.get('Geburtstag', ''))
    infos              = row.get('Infos', '').strip() or None
    ticketart          = row.get('Ticketart', '').strip()
    unterkunft         = row.get('Unterkunft', '').strip()
    charakter          = row.get('Charakter', '').strip() or None
    gruppe             = row.get('Gruppe', '').strip() or None
    beschreibung       = row.get('Beschreibung', '').strip() or None
    char_type          = row.get('Typ', '').strip() or None
    orga               = row.get('OrgaInfo', '').strip() or None
    bestaetigt         = row.get(col_bestaetigt, '').strip()
    bezahlt            = row.get(col_bezahlt, '').strip()

    cat_id = get_category(ticketart, unterkunft)
    status = get_status(bestaetigt, bezahlt, orga or '')
    rid    = str(uuid.uuid4())
    crypt  = uuid.uuid4().hex[:8].upper()

    print(f"""INSERT INTO "Registrations" (
  "Id","EventId","FirstName","LastName","Email","Address","BirthDate",
  "ParticipantCategoryId","AgbAccepted","ImportantInfo",
  "CharacterName","CharacterGroup","CharacterDescription","CharacterType",
  "TransferNote","Status","CryptCode","CreatedAt"
) VALUES (
  '{rid}','{EVENT_ID}',{esc(first)},{esc(last)},{esc(email)},{esc(address)},'{birthday}T00:00:00Z',
  '{cat_id}',true,{esc(infos)},
  {esc(charakter)},{esc(gruppe)},{esc(beschreibung)},{esc(char_type)},
  {esc(orga)},'{status}','{crypt}',NOW()
);""")
    count += 1

print("COMMIT;")
fh.close()
print(f"-- {count} Registrierungen importiert.", file=sys.stderr)
