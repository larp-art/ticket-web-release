import { Navigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { ADMIN_ROLES, useAuth } from '../../context/AuthContext'
import { useMyPermissions } from '../../hooks/useMyPermissions'
import { useEventAccess } from '../../hooks/useEventAccess'

// Dashboard (/admin): Zugang über das Recht "Dashboard sehen" der Rollen-Matrix (Admin immer; vorbelegt für die eingebauten
// Admin-Rollen außer CheckIn). Ohne das Recht geht es zur passenden Startseite: Veranstaltungen (ohne Admin-Rolle für alle, aber
// mit Freigabe oder dem Recht zum Anlegen), Orga, Infomails, Check-In oder Ticketverwaltung.
export default function RequireDashboard({ children }: { children: React.ReactNode }) {
  const { t } = useTranslation()
  const { token, user } = useAuth()
  const { data: perms, isLoading } = useMyPermissions()
  const { staff, hasEventArea } = useEventAccess()
  if (!token) return <Navigate to="/login" replace />
  if (isLoading) return <div className="p-8 text-[color:var(--acf-888888,#888888)]">{t('admin.common.loading')}</div>
  if (perms?.canSeeDashboard) return <>{children}</>
  const roles = user?.roles ?? []
  const target = !staff && hasEventArea ? '/admin/events'
    : perms?.canAccessOrga ? '/admin/orga'
    : perms?.canManageInfomails ? '/admin/infomails'
    : roles.includes('CheckIn') ? '/admin/checkin'
    : roles.some(r => ADMIN_ROLES.includes(r)) ? '/admin/tickets'
    : '/'
  return <Navigate to={target} replace />
}
