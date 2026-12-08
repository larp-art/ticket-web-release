import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { compareText } from '../../utils/format'

export interface InfomailRecipient { id: string; name: string; email: string; ticketType: string; alreadySent: boolean }
/** others = außerhalb der Zielgruppe, nur für den Versand an einzelne Personen */
export interface InfomailRecipients { total: number; alreadySent: number; recipients: InfomailRecipient[]; others: InfomailRecipient[] }

const hint = 'text-[13px] text-[color:var(--acf-888888,#888888)] m-0'
const input = 'w-full px-3 py-2 bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-3a3a3a,#3a3a3a)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm box-border'

/** Auswahl einzelner Empfänger: auch Personen außerhalb der Zielgruppe und solche, die die Mail schon bekommen haben */
export default function InfomailPersonPicker({ recipients, selected, onChange, onPreview }: {
  recipients: InfomailRecipients; selected: string[]; onChange: (ids: string[]) => void; onPreview: (id: string) => void
}) {
  const { t } = useTranslation()
  const [search, setSearch] = useState('')
  const q = search.trim().toLowerCase()
  const outside = new Set(recipients.others.map(r => r.id))
  const people = [...recipients.recipients, ...recipients.others]
    .sort((a, b) => compareText(a.name, b.name))
    .filter(r => !q || r.name.toLowerCase().includes(q) || r.email.toLowerCase().includes(q))
  return (
    <>
      <input value={search} onChange={e => setSearch(e.target.value)} placeholder={t('admin.infomailEditor.singleSearch')} className={`${input} mb-2`} />
      <div className="max-h-52 overflow-y-auto border border-[color:var(--ac-2c2c2c,#2c2c2c)] rounded mb-2">
        {people.length === 0 && <p className={`${hint} p-2`}>{t('admin.infomailEditor.singleNone')}</p>}
        {people.map(r => (
          // Handy: Name und Adresse umbrechend in eigener Zeile, Kennzeichen und Vorschau darunter
          <div key={r.id} className="flex flex-wrap md:flex-nowrap items-center gap-x-2 gap-y-0.5 px-2 py-1 max-md:py-2 border-b border-[color:var(--ac-222222,#222222)] last:border-b-0">
            <label className="flex items-center gap-2 flex-1 min-w-0 max-md:basis-full cursor-pointer text-[13px] text-[color:var(--acf-dddddd,#dddddd)]">
              <input type="checkbox" checked={selected.includes(r.id)}
                onChange={e => onChange(e.target.checked ? [...selected, r.id] : selected.filter(id => id !== r.id))} />
              <span className="truncate max-md:whitespace-normal max-md:[overflow-wrap:anywhere]">{r.name}{r.ticketType ? ` — ${r.ticketType}` : ''} <span className="text-[color:var(--acf-777777,#777777)]">{r.email}</span></span>
            </label>
            {r.alreadySent && <span className="text-[11px] text-[color:var(--acf-77cc77,#77cc77)] whitespace-nowrap">{t('admin.infomailEditor.singleAlreadySent')}</span>}
            {outside.has(r.id) && <span className="text-[11px] text-[color:var(--acf-f0c060,#f0c060)] whitespace-nowrap">{t('admin.infomailEditor.singleOutside')}</span>}
            <button type="button" onClick={() => onPreview(r.id)} className="text-[11px] text-[color:var(--acf-88aaff,#88aaff)] bg-transparent border-0 cursor-pointer p-0 whitespace-nowrap max-md:ml-auto max-md:py-1">
              {t('admin.infomailEditor.singlePreview')}
            </button>
          </div>
        ))}
      </div>
    </>
  )
}
