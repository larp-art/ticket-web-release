import { useState, type ReactNode } from 'react'
import FlagIcon from '../FlagIcon'

interface LocalizedFieldProps {
  de: string
  en: string
  onDeChange: (value: string) => void
  onEnChange: (value: string) => void
  renderInput: (value: string, onChange: (value: string) => void, lang: 'de' | 'en') => ReactNode
}

// DE/EN-Umschalter für Admin-Formularfelder mit Übersetzungs-Pendant (z.B. Title/TitleEn).
// Rendert das Feld per renderInput-Render-Prop, damit das aufrufende Formular die gewohnte
// Eingabe-Komponente (input/textarea/RichTextEditor) samt Styling weiterverwenden kann.
export default function LocalizedField({ de, en, onDeChange, onEnChange, renderInput }: LocalizedFieldProps) {
  const [lang, setLang] = useState<'de' | 'en'>('de')

  return (
    <div>
      <div className="flex gap-1 mb-1">
        {(['de', 'en'] as const).map(code => (
          <button key={code} type="button" onClick={() => setLang(code)}
            className={`flex items-center gap-1 px-2 py-[0.15rem] rounded text-[0.7rem] border ${
              lang === code ? 'bg-[color:var(--ac-333333,#333333)] border-[color:var(--ac-555555,#555555)] text-[color:var(--acf-e8e8e8,#e8e8e8)]' : 'bg-transparent border-transparent text-[color:var(--acf-777777,#777777)]'
            }`}>
            <FlagIcon code={code} size={14} />
            {code === 'en' && en.trim() === '' && <span className="text-[color:var(--acf-aa5555,#aa5555)]">●</span>}
          </button>
        ))}
      </div>
      {lang === 'de'
        ? renderInput(de, onDeChange, 'de')
        : renderInput(en, onEnChange, 'en')}
    </div>
  )
}
