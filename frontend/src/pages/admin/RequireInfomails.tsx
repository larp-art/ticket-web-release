import { Navigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../context/AuthContext'
import { useMyPermissions } from '../../hooks/useMyPermissions'

// Zugang zu den Infomails (/admin/infomails…): allein über das Recht "Infomails" der Rollen-Matrix (Admin hat es immer) —
// so kommen auch eigene Rollen ohne Admin-Zugang hinein (z.B. ein Plot-Team), wie beim Orga-Bereich (RequireOrga).
export default function RequireInfomails({ children }: { children: React.ReactNode }) {
  const { t } = useTranslation()
  const { token } = useAuth()
  const { data, isLoading } = useMyPermissions()
  if (!token) return <Navigate to="/login" replace />
  if (isLoading) return <div className="p-8 text-[color:var(--acf-888888,#888888)]">{t('admin.common.loading')}</div>
  if (!data?.canManageInfomails) return <Navigate to="/" replace />
  return <>{children}</>
}
