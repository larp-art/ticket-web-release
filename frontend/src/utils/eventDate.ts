// Beginn/Ende einer Veranstaltung (Event.startDate/endDate): im Editor als deutsche Ortszeit eingegeben und vom Server
// nur als UTC markiert gespeichert ("2027-05-01T18:00:00Z" heißt 18:00 Uhr vor Ort). new Date() würde das als echtes
// UTC lesen und in der Zeitzone des Browsers zeigen (in Deutschland 19:00/20:00, ab 22 Uhr sogar den Folgetag).
// Darum die Zeitzonenangabe abschneiden: so entsteht dieselbe Uhrzeit als lokale Zeit, für alle Betrachtenden gleich.
export function eventDate(iso: string): Date {
  const wall = iso.replace(/(Z|[+-]\d{2}:?\d{2})$/i, '')
  return new Date(wall.length === 10 ? `${wall}T00:00:00` : wall)
}

// Veranstaltung vorbei? Mit Uhrzeit ab dem Ende, ohne Uhrzeit ab dem Tag nach dem letzten Tag (wie der Server,
// CancellationSchedules.EventEndUtc). Vergangene stehen in der Liste unter "Vergangene Veranstaltungen", ohne Anmeldung.
export function eventEnded(ev: { endDate: string; hasTime?: boolean }, now: Date = new Date()): boolean {
  const end = eventDate(ev.endDate)
  const until = ev.hasTime ? end : new Date(end.getFullYear(), end.getMonth(), end.getDate() + 1)
  return now >= until
}
