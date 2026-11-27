import { Navigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useLegal } from '../../hooks/useLegal'
import ContentPage from './ContentPage'

// Feste Adressen /impressum und /datenschutz: zeigen auf die in Einstellungen → Rechtliches zugeordnete Seite. Hat sie einen
// anderen Slug, wird umgeleitet; sonst (gleicher Slug oder keine Zuordnung) ganz normal die CMS-Seite mit diesem Slug.
export default function LegalRedirect({ kind }: { kind: 'imprint' | 'privacy' }) {
  const { t } = useTranslation()
  const { data: legal, isLoading } = useLegal()
  const fixedSlug = kind === 'imprint' ? 'impressum' : 'datenschutz'

  if (isLoading) return <div style={{ padding: '3rem', color: 'var(--muted)' }}>{t('public.loading')}</div>
  const page = kind === 'imprint' ? legal?.imprint : legal?.privacy
  if (page && page.slug !== fixedSlug) return <Navigate to={`/${page.slug}`} replace />
  return <ContentPage slug={fixedSlug} />
}
