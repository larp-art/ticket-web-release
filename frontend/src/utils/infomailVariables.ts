// Platzhalter für Infomails. Der Server ersetzt sie beim Versand (InfomailController.SubstituteVariables);
// "sample" ist der Beispielwert, den auch die Vorschau ohne echte Anmeldung zeigt (SubstituteSample).
import type { TFunction } from 'i18next'
import { formatDate } from './format'
import { euro } from './money'

// sample ist der deutsche Beispielwert (Rückfallebene); gezeigt wird infomailSample(): übersetzt, Datum und Betrag in der
// Schreibweise der Sprache.
export interface InfomailVariable { key: string; labelKey: string; sample: string; groupKey: string; date?: string; amount?: number }

export const INFOMAIL_VARIABLES: InfomailVariable[] = [
  { key: '{{vorname}}',                  labelKey: 'firstName',       sample: 'Anna',                         groupKey: 'player' },
  { key: '{{nachname}}',                 labelKey: 'lastName',        sample: 'Mustermann',                   groupKey: 'player' },
  { key: '{{email}}',                    labelKey: 'email',           sample: 'anna@example.com',             groupKey: 'player' },
  { key: '{{geburtsdatum}}',             labelKey: 'birthDate',       sample: '15.03.1990', date: '1990-03-15',                   groupKey: 'player' },
  { key: '{{adresse}}',                  labelKey: 'address',         sample: 'Musterstraße 1, 12345 Berlin', groupKey: 'player' },
  { key: '{{veranstaltung}}',            labelKey: 'eventName',       sample: 'SommerLARP 2026',              groupKey: 'event' },
  { key: '{{veranstaltung_untertitel}}', labelKey: 'eventSubtitle',   sample: 'Im Reich der Schatten',        groupKey: 'event' },
  { key: '{{veranstaltung_start}}',      labelKey: 'eventStart',      sample: '18.07.2026', date: '2026-07-18',                   groupKey: 'event' },
  { key: '{{veranstaltung_ende}}',       labelKey: 'eventEnd',        sample: '21.07.2026', date: '2026-07-21',                   groupKey: 'event' },
  { key: '{{veranstaltung_ort}}',        labelKey: 'eventLocation',   sample: 'Burg Waldenstein',             groupKey: 'event' },
  { key: '{{ticketnummer}}',             labelKey: 'ticketNumber',    sample: '42',                           groupKey: 'ticket' },
  { key: '{{tickettyp}}',                labelKey: 'ticketType',      sample: 'Spielerticket',                groupKey: 'ticket' },
  { key: '{{status}}',                   labelKey: 'status',          sample: 'Bestätigt',                    groupKey: 'ticket' },
  { key: '{{code}}',                     labelKey: 'code',            sample: 'AB12CD34',                     groupKey: 'ticket' },
  // Knöpfe und Links (Server: InfomailRenderer.SubstituteLinks); die zum Charakter bleiben leer, wenn Anpassen nicht freigeschaltet ist
  { key: '{{ticket_button}}',            labelKey: 'ticketButton',    sample: '[Zum Ticket]',                 groupKey: 'ticket' },
  { key: '{{ticket_link}}',              labelKey: 'ticketLink',      sample: 'https://…/meine-buchung',      groupKey: 'ticket' },
  { key: '{{charakter_button}}',         labelKey: 'characterButton', sample: '[Charakter anpassen]',         groupKey: 'assignment' },
  { key: '{{charakter_link}}',           labelKey: 'characterLink',   sample: 'https://…/charakter-anpassen', groupKey: 'assignment' },
  { key: '{{charakter_name}}',           labelKey: 'characterName',   sample: 'Elara Mondlicht',              groupKey: 'assignment' },
  { key: '{{charakter_typ}}',            labelKey: 'characterType',   sample: 'Waldläufer',                   groupKey: 'assignment' },
  { key: '{{charakter_gruppe}}',         labelKey: 'characterGroup',  sample: 'Die Freien',                   groupKey: 'assignment' },
  { key: '{{zugeteilte_gruppe}}',        labelKey: 'assignedGroup',   sample: 'Gruppe Nord',                  groupKey: 'assignment' },
  { key: '{{zugeteilter_raum}}',         labelKey: 'assignedRoom',    sample: 'Zimmer 7',                     groupKey: 'assignment' },
  { key: '{{betrag}}',                   labelKey: 'totalAmount',     sample: '45,00 €', amount: 45,                      groupKey: 'payment' },
  { key: '{{bezahlt}}',                  labelKey: 'paidAmount',      sample: '20,00 €', amount: 20,                      groupKey: 'payment' },
  { key: '{{frist}}',                    labelKey: 'paymentDeadline', sample: '31.08.2026', date: '2026-08-31',                   groupKey: 'payment' },
  { key: '{{paypal_link}}',              labelKey: 'payPalLink',      sample: 'https://paypal.me/beispielverein/25.00EUR', groupKey: 'payment' },
]

const DAY: Intl.DateTimeFormatOptions = { day: '2-digit', month: '2-digit', year: 'numeric' }

/** Beispielwert eines Platzhalters in der Sprache der Oberfläche */
export function infomailSample(v: InfomailVariable, t: TFunction): string {
  if (v.date) return formatDate(`${v.date}T12:00:00`, DAY)
  if (v.amount != null) return euro(v.amount)
  return t(`admin.infomailEditor.samples.${v.labelKey}`, { defaultValue: v.sample })
}

export const INFOMAIL_VARIABLE_GROUPS = ['player', 'event', 'ticket', 'assignment', 'payment']
