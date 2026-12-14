// Inline-SVG-Flaggen statt Emoji — Flaggen-Emoji-Sequenzen (Regional Indicators) werden auf
// manchen Windows-Browsern/Font-Stacks nicht als Farbglyphe gerendert (unsichtbar statt Flagge),
// da kein Emoji-Font in der Fallback-Kette greift. SVGs sind dagegen font-unabhängig garantiert sichtbar.
export default function FlagIcon({ code, size = 20 }: { code: string; size?: number }) {
  const height = Math.round(size * 0.7)
  const style = { display: 'block', borderRadius: 2, flexShrink: 0 } as const

  if (code === 'de') {
    return (
      <svg viewBox="0 0 5 3" width={size} height={height} style={style} aria-hidden="true">
        <rect width="5" height="1" y="0" fill="#000000" />
        <rect width="5" height="1" y="1" fill="#DD0000" />
        <rect width="5" height="1" y="2" fill="#FFCE00" />
      </svg>
    )
  }

  // Jede andere Sprache als Kürzel: Eine Sprache ist kein Land, und für beliebige eigene Sprachen gibt es keine Flagge
  if (code !== 'en') {
    return (
      <svg viewBox="0 0 20 14" width={size} height={height} style={style} role="img" aria-label={code}>
        <rect width="20" height="14" rx="2" fill="#4b5563" />
        <text x="10" y="10.2" textAnchor="middle" fontSize="8" fontWeight="700" fontFamily="Arial, sans-serif" fill="#fff">
          {code.slice(0, 2).toUpperCase()}
        </text>
      </svg>
    )
  }

  // Vereinfachter Union Jack für "en"
  return (
    <svg viewBox="0 0 60 30" width={size} height={height} style={style} aria-hidden="true">
      <rect width="60" height="30" fill="#00247d" />
      <path d="M0,0 L60,30 M60,0 L0,30" stroke="#fff" strokeWidth="6" />
      <path d="M0,0 L24,12 M0,30 L24,18 M60,0 L36,12 M60,30 L36,18" stroke="#cf142b" strokeWidth="4" />
      <path d="M30,0 V30 M0,15 H60" stroke="#fff" strokeWidth="10" />
      <path d="M30,0 V30 M0,15 H60" stroke="#cf142b" strokeWidth="6" />
    </svg>
  )
}
