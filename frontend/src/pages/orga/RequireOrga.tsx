import { Navigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../context/AuthContext'
import { useOrgaAccess } from './orgaApi'

// Zugang zum Orga-Bereich (/admin/orga…): allein über das Modul-Recht "Orga-Bereich" der Rollen-Matrix (und das aktivierte
// Addon) — nicht über die festen Admin-Rollen. So kommen auch eigene Rollen ohne Admin-Zugang (z.B. ein "Plot-Team") hinein;
// sie sehen in der Admin-Leiste dann nur den Menüpunkt "Orga" (siehe AdminNavbar, isOrgaOnly).
export default function RequireOrga({ children }: { children: React.ReactNode }) {
  const { t } = useTranslation()
  const { token } = useAuth()
  const { loading, canAccess } = useOrgaAccess()
  if (!token) return <Navigate to="/login" replace />
  if (loading) return <div className="p-8 text-[color:var(--acf-888888,#888888)]">{t('orga.loading')}</div>
  if (!canAccess) return <Navigate to="/" replace />
  return <>{children}</>
}
