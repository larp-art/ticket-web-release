import { Navigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../context/AuthContext'
import { EventRight, useEventAccess } from '../../hooks/useEventAccess'
import { useMyPermissions } from '../../hooks/useMyPermissions'

// Zugang zu den Infomails (/admin/infomails…) über das Recht "Infomails" der Rollen-Matrix (Admin hat es immer) — so kommen auch
// eigene Rollen ohne Admin-Zugang hinein (z.B. ein Plot-Team), wie beim Orga-Bereich (RequireOrga). Mit "Infomails" nur in einzelnen
// Veranstaltungen (Freigabe) geht es auf die Versandseite (InfomailsPage), nicht in den Designer (edit).
export default function RequireInfomails({ edit = false, children }: { edit?: boolean; children: React.ReactNode }) {
  const { t } = useTranslation()
  const { token } = useAuth()
  const { data, isLoading } = useMyPermissions()
  const shared = useEventAccess().hasAny(EventRight.Infomails)
  if (!token) return <Navigate to="/login" replace />
  if (isLoading) return <div className="p-8 text-[color:var(--acf-888888,#888888)]">{t('admin.common.loading')}</div>
  if (!data?.canManageInfomails) {
    if (!shared) return <Navigate to="/" replace />
    if (edit) return <Navigate to="/admin/infomails" replace />
  }
  return <>{children}</>
}
