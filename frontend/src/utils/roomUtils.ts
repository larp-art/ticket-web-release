/** Splits "Area / RoomName" or "Area - RoomName" → [area, roomShort]. Returns [null, name] if no separator. */
export function parseRoom(name: string): [string | null, string] {
  const sep = name.includes(' / ') ? ' / ' : name.includes(' - ') ? ' - ' : null
  if (!sep) return [null, name]
  const idx = name.indexOf(sep)
  return [name.slice(0, idx).trim(), name.slice(idx + sep.length).trim()]
}

/** Strips bed-number suffix "(N/M)" for cabin-level grouping: "Schwalbe (2/8)" → "Schwalbe" */
export function cabinKey(room: string): string {
  return room.replace(/\s*\(\d+\/\d+\)$/, '').trim()
}
