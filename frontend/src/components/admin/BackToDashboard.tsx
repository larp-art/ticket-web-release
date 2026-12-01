import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useNoDashboard } from '../../hooks/useMyPermissions'

/** "← Dashboard" über einer Adminseite. Ohne das Recht "Dashboard sehen" würde der Link nur im Kreis führen und fehlt deshalb. */
export default function BackToDashboard() {
  const { t } = useTranslation()
  if (useNoDashboard()) return null
  return <Link to="/admin" className="text-[color:var(--acf-888888,#888888)] text-sm">← {t('common.dashboard')}</Link>
}
