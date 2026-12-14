import { useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { WEBMAIL_APP_URL } from '../../hooks/useWebmailInbox'

// Postfach (Webmail-Addon) als Unterseite des Backends: die Oberfläche des Addons im iframe unter der Admin-Leiste.
// Gleiche Origin — der Webmailer liest das Login-Token selbst aus localStorage, kein access_token in der URL nötig.
// ?konto=<id> öffnet direkt dieses Postfach (Link aus Admin-Leiste/Orga-Dashboard). Zugang: RequireMailbox.
export default function MailboxPage() {
  const { t } = useTranslation()
  const [params] = useSearchParams()
  const account = params.get('konto')
  const src = account && /^[0-9a-f-]{36}$/i.test(account) ? `${WEBMAIL_APP_URL}mail/${account}` : WEBMAIL_APP_URL

  return (
    <iframe
      key={src}
      title={t('mailbox.title')}
      src={src}
      className="flex-1 w-full border-0 min-h-0 [background:var(--at-bg,var(--ac-inverse))]"
    />
  )
}
