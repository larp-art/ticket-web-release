import { Navigate, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../context/AuthContext'
import { WEBMAIL_APP_URL, useWebmailInbox } from '../../hooks/useWebmailInbox'

// Postfach (Webmail-Addon) als Unterseite des Backends: die Oberfläche des Addons im iframe unter der Admin-Leiste.
// Gleiche Origin — der Webmailer liest das Login-Token selbst aus localStorage, kein access_token in der URL nötig.
// ?konto=<id> öffnet direkt dieses Postfach (Link aus Admin-Leiste/Orga-Dashboard).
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
      className="flex-1 w-full border-0"
      style={{ minHeight: 0, background: 'var(--at-bg, var(--ac-ffffff,#ffffff))' }}
    />
  )
}

// Zugang wie im Addon: Admins und die dort freigegebenen Rollen — entschieden über den Abruf des Posteingangs.
export function RequireMailbox({ children }: { children: React.ReactNode }) {
  const { t } = useTranslation()
  const { token } = useAuth()
  const inbox = useWebmailInbox(!!token)
  if (!token) return <Navigate to="/login" replace />
  if (inbox.loading) return <div className="p-4 sm:p-8 text-[color:var(--acf-888888,#888888)]">{t('mailbox.loading')}</div>
  if (!inbox.available) return <Navigate to="/admin" replace />
  return <>{children}</>
}
