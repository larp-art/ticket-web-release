import type { ReactNode } from 'react'

/** Beschriftete Angabe in den Ticket-Details */
export function Detail({ label, value, mono }: { label: string; value: string; mono?: boolean }) {
  return (
    <div className="flex gap-1 flex-wrap items-start">
      <span className="text-fg-muted min-w-[130px] shrink-0 text-[0.82rem] pt-0.5">{label}:</span>
      <span className="text-fg-strong whitespace-pre-wrap text-[0.85rem]"
        style={{ fontFamily: mono ? 'monospace' : undefined, letterSpacing: mono ? '0.04em' : undefined }}>
        {value}
      </span>
    </div>
  )
}

// Kleine Marke in der Platzanzeige (überbucht / Warteliste), farbig hinterlegt statt „+1“ neben den Zahlen
export function SeatBadge({ color, children }: { color: string; children: ReactNode }) {
  return (
    <span className="inline-block ml-[4px] py-0 px-[6px] rounded-[9px] leading-[1.5] text-[length:0.7rem] font-semibold" style={{ color, background: `color-mix(in srgb, ${color} 13%, transparent)`, border: `1px solid color-mix(in srgb, ${color} 40%, transparent)` }}>
      {children}
    </span>
  )
}
