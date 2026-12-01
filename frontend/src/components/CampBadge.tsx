import { CAMP_SYMBOLS } from '../utils/campSymbols'
import { contrastText, groupInitials } from '../utils/groupColors'
import type { CampGroup } from '../types/campGroups'

export function CampSymbol({ name, size }: { name: string; size: number }) {
  const path = CAMP_SYMBOLS[name]
  if (!path) return null
  return (
    <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 -960 960 960" width={size} height={size} fill="currentColor" aria-hidden="true" data-symbol={name}>
      <path d={path} />
    </svg>
  )
}

/** Hat die Lagergruppe ein eigenes Bild oder ein (bekanntes) Symbol? */
export const hasCrest = (camp: Pick<CampGroup, 'imageUrl' | 'symbol'>) =>
  !!camp.imageUrl || (!!camp.symbol && camp.symbol in CAMP_SYMBOLS)

/** Wappen einer Lagergruppe: eigenes Bild, sonst Symbol, sonst Anfangsbuchstaben, auf der Farbe der Lagergruppe. */
export function CampBadge({ camp, size = 20, radius }: {
  camp: Pick<CampGroup, 'name' | 'color' | 'symbol' | 'imageUrl'>
  size?: number
  radius?: number
}) {
  const symbol = camp.symbol && camp.symbol in CAMP_SYMBOLS ? camp.symbol : null
  return (
    <span data-camp-badge={camp.name} style={{
      width: size, height: size, borderRadius: radius ?? Math.max(3, Math.round(size / 6)), flexShrink: 0, overflow: 'hidden',
      background: camp.color, color: contrastText(camp.color),
      display: 'inline-flex', alignItems: 'center', justifyContent: 'center',
      fontSize: Math.max(8, Math.floor(size * 0.38)), fontWeight: 700, lineHeight: 1,
    }}>
      {camp.imageUrl
        ? <img src={camp.imageUrl} alt="" draggable={false} style={{ width: '100%', height: '100%', objectFit: 'contain', padding: Math.round(size * 0.06), boxSizing: 'border-box' }} />
        : symbol ? <CampSymbol name={symbol} size={Math.round(size * 0.72)} /> : groupInitials(camp.name)}
    </span>
  )
}
