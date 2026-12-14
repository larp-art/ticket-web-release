import { Navigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../context/AuthContext'
import { useWebmailInbox } from '../../hooks/useWebmailInbox'

// Zugang wie im Addon: Admins und die dort freigegebenen Rollen — entschieden über den Abruf des Posteingangs.
export default function RequireMailbox({ children }: { children: React.ReactNode }) {
  const { t } = useTranslation()
  const { token } = useAuth()
  const inbox = useWebmailInbox(!!token)
  if (!token) return <Navigate to="/login" replace />
  if (inbox.loading) return <div className="p-4 sm:p-8 text-fg-muted">{t('mailbox.loading')}</div>
  if (!inbox.available) return <Navigate to="/admin" replace />
  return <>{children}</>
}
