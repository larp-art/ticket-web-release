import { useState, useRef, useEffect } from 'react'
import { useTranslation } from 'react-i18next'
import { SUPPORTED_LANGUAGES } from '../i18n/config'
import FlagIcon from './FlagIcon'

// Flaggen-Umschalter für die Navbar (öffentlich + Admin). Sprache wird von i18next selbst
// in localStorage gemerkt (siehe i18n/config.ts) — hier nur die Auswahl-UI.
export default function LanguageSwitcher({ dark = false }: { dark?: boolean }) {
  const { i18n } = useTranslation()
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)

  const current = SUPPORTED_LANGUAGES.find(l => l.code === i18n.language) ?? SUPPORTED_LANGUAGES[0]

  useEffect(() => {
    if (!open) return
    const handler = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false)
    }
    document.addEventListener('mousedown', handler)
    return () => document.removeEventListener('mousedown', handler)
  }, [open])

  return (
    <div ref={ref} className="relative">
      <button
        onClick={() => setOpen(v => !v)}
        aria-label="Sprache wählen / Select language"
        className="bg-transparent border-0 cursor-pointer p-0 flex items-center leading-none opacity-85 hover:opacity-100">
        <FlagIcon code={current.code} />
      </button>
      {open && (
        <div className="absolute right-0 top-[calc(100%+8px)] rounded-lg shadow-xl overflow-hidden z-[200]"
          style={{
            background: dark ? '#141414' : '#fff',
            border: `1px solid ${dark ? '#2a2a2a' : '#e5e7eb'}`,
            minWidth: 140,
          }}>
          {SUPPORTED_LANGUAGES.map(lang => (
            <button
              key={lang.code}
              onClick={() => { i18n.changeLanguage(lang.code); setOpen(false) }}
              className="flex items-center gap-2 w-full px-3 py-2 bg-transparent border-0 cursor-pointer text-left text-sm"
              style={{
                color: lang.code === i18n.language ? (dark ? '#fff' : '#111') : (dark ? '#999' : '#666'),
                fontWeight: lang.code === i18n.language ? 600 : 400,
              }}>
              <FlagIcon code={lang.code} />
              {lang.label}
            </button>
          ))}
        </div>
      )}
    </div>
  )
}
