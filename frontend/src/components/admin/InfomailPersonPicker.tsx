import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { compareText } from '../../utils/format'

export interface InfomailRecipient { id: string; name: string; email: string; ticketType: string; alreadySent: boolean }
/** others = außerhalb der Zielgruppe, nur für den Versand an einzelne Personen */
export interface InfomailRecipients { total: number; alreadySent: number; recipients: InfomailRecipient[]; others: InfomailRecipient[] }

const hint = 'text-[13px] text-fg-muted m-0'
const input = 'w-full px-3 py-2 bg-ac-bg border border-ac-line-mid rounded text-fg-strong text-sm box-border'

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
      <div className="max-h-52 overflow-y-auto border border-ac-line-soft rounded mb-2">
        {people.length === 0 && <p className={`${hint} p-2`}>{t('admin.infomailEditor.singleNone')}</p>}
        {people.map(r => (
          // Handy: Name und Adresse umbrechend in eigener Zeile, Kennzeichen und Vorschau darunter
          <div key={r.id} className="flex flex-wrap md:flex-nowrap items-center gap-x-2 gap-y-0.5 px-2 py-1 max-md:py-2 border-b border-ac-overlay last:border-b-0">
            <label className="flex items-center gap-2 flex-1 min-w-0 max-md:basis-full cursor-pointer text-[13px] text-fg-strong">
              <input type="checkbox" checked={selected.includes(r.id)}
                onChange={e => onChange(e.target.checked ? [...selected, r.id] : selected.filter(id => id !== r.id))} />
              <span className="truncate max-md:whitespace-normal max-md:[overflow-wrap:anywhere]">{r.name}{r.ticketType ? ` — ${r.ticketType}` : ''} <span className="text-fg-muted">{r.email}</span></span>
            </label>
            {r.alreadySent && <span className="text-[11px] text-fg-success whitespace-nowrap">{t('admin.infomailEditor.singleAlreadySent')}</span>}
            {outside.has(r.id) && <span className="text-[11px] text-fg-warning-bright whitespace-nowrap">{t('admin.infomailEditor.singleOutside')}</span>}
            <button type="button" onClick={() => onPreview(r.id)} className="text-[11px] text-fg-info bg-transparent border-0 cursor-pointer p-0 whitespace-nowrap max-md:ml-auto max-md:py-1">
              {t('admin.infomailEditor.singlePreview')}
            </button>
          </div>
        ))}
      </div>
    </>
  )
}
