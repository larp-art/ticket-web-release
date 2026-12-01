import { useTranslation } from 'react-i18next'

// Abschaltbare Bereiche einer Veranstaltung (Server: EventModules). Im Veranstaltungs-Editor oben unter "Konfiguration",
// in den Einstellungen (Konfiguration → Events) als Vorlage für neue Veranstaltungen. Ein abgeschalteter Bereich verschwindet
// aus dem Editor und ist auch für Anmeldung, Eventseite und Mails aus; seine Daten bleiben gespeichert.
// "lateFees" ist im Editor das Feld lateFeeEnabled der Veranstaltung.
interface ModuleItem { key: string; sub?: string }
export const EVENT_MODULE_GROUPS: { key: string; items: ModuleItem[] }[] = [
  { key: 'registration', items: [{ key: 'targetAudience' }, { key: 'minAge' }, { key: 'characterTypes' }, { key: 'additionalBookings' }] },
  { key: 'payments', items: [{ key: 'paymentRecipients' }, { key: 'paymentDeadline' }, { key: 'discounts' }, { key: 'lateFees' }, { key: 'cancellation' }, { key: 'vatPercent' }] },
  { key: 'onSite', items: [{ key: 'checkIn', sub: 'cashSurcharge' }] },
  { key: 'eventPage', items: [{ key: 'accommodation' }, { key: 'cateringTavern' }, { key: 'notices' }, { key: 'additionalContent' }] },
]

// Fehlt ein Schlüssel, gilt er als an — außer diesen (wie EventModules.DefaultOff auf dem Server)
const DEFAULT_OFF = new Set(['perCategoryPaymentRecipients', 'waitlistWhenFull', 'lateFees'])
export const moduleDefault = (key: string) => !DEFAULT_OFF.has(key)
export const ALL_EVENT_MODULE_KEYS = [
  ...EVENT_MODULE_GROUPS.flatMap(g => g.items.flatMap(i => i.sub ? [i.key, i.sub] : [i.key])),
  'perCategoryPaymentRecipients', 'waitlistWhenFull',
]

export function EventModuleSwitches({ values, onChange, disabled, hasData, look, locked = [] }: {
  values: Record<string, boolean>
  onChange: (key: string, on: boolean) => void
  disabled: boolean
  // Hat der Bereich schon Daten? Dann vor dem Abschalten nachfragen (die Daten bleiben, wirken aber nicht mehr)
  hasData?: (key: string) => boolean
  look: 'editor' | 'settings'
  // Bereiche, die diese Person nicht umschalten darf
  locked?: string[]
}) {
  const { t } = useTranslation()
  const on = (key: string) => values[key] ?? moduleDefault(key)
  const label = (key: string) => t(`admin.eventModules.${key}`)
  const toggle = (key: string, next: boolean) => {
    if (!next && hasData?.(key) && !confirm(t('admin.eventModules.offWithData', { area: label(key) }))) return
    onChange(key, next)
  }
  const editor = look === 'editor'
  const blockCls = editor ? 'rounded border border-[color:var(--ac-2a2a2a,#2a2a2a)] bg-[color:var(--ac-111111,#111111)] p-3' : 'rounded border border-border bg-bg p-3'
  const titleCls = editor ? 'text-[0.78rem] text-[color:var(--acf-888888,#888888)]' : 'text-[0.78rem] text-muted'
  const labelCls = editor ? 'text-[0.88rem] text-[color:var(--acf-cccccc,#cccccc)]' : 'text-sm text-content'
  const hintCls = editor ? 'block text-[0.75rem] text-[color:var(--acf-777777,#777777)]' : 'block text-[0.75rem] text-muted'

  const row = (key: string, nested = false, parentOn = true) => (
    <label key={key} data-module={key}
      className={`flex items-start gap-2 py-1 ${nested ? 'pl-6' : ''} ${disabled || !parentOn || locked.includes(key) ? 'opacity-50' : 'cursor-pointer'}`}>
      <input type="checkbox" className="mt-[3px]" checked={on(key) && parentOn} disabled={disabled || !parentOn || locked.includes(key)}
        onChange={e => toggle(key, e.target.checked)} />
      <span className={labelCls}>
        {label(key)}
        <span className={hintCls}>{t(`admin.eventModules.${key}Hint`)}</span>
      </span>
    </label>
  )

  return (
    <div className="grid gap-3 md:grid-cols-2" data-event-modules>
      {EVENT_MODULE_GROUPS.map(g => (
        <div key={g.key} className={blockCls}>
          <p className={`${titleCls} font-semibold uppercase tracking-wide mb-1`}>{t(`admin.eventModules.groups.${g.key}`)}</p>
          {g.items.map(item => (
            <div key={item.key}>
              {row(item.key)}
              {item.sub && row(item.sub, true, on(item.key))}
            </div>
          ))}
        </div>
      ))}
    </div>
  )
}
