import { Link, useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useNoDashboard } from '../../hooks/useMyPermissions'
import { useAddonDock, useAddonText } from '../../hooks/useAddonDock'

// Addon-Oberfläche unter dem Backend-Menü (Darstellung "embedded", einstellbar je Eintrag unter Einstellungen → Addons). Die Oberfläche
// liegt auf derselben Domain und liest die Anmeldung selbst; der Kern kennt nur Pfad und Namen aus /api/plugins/dock. Ein Link aus der
// Oberfläche zurück ins Backend lädt das Backend nicht im Rahmen, sondern verlässt ihn (breakOutOfSelfFrame im Admin-Layout).
export default function AddonEmbedPage() {
  const { t } = useTranslation()
  const noDashboard = useNoDashboard()
  const text = useAddonText()
  const { addon, id } = useParams<{ addon: string; id: string }>()
  const { data, isLoading } = useAddonDock()
  const item = data?.find(i => i.addon === addon && i.id === id)

  if (isLoading) return <p className="p-8 text-sm text-muted">{t('admin.common.loading')}</p>
  if (!item)
    return (
      <div className="p-8">
        <p className="text-sm text-muted">{t('admin.addons.embedNotFound')}</p>
        <Link to={noDashboard ? '/' : '/admin'} className="text-sm">← {t(noDashboard ? 'common.backToSite' : 'common.dashboard')}</Link>
      </div>
    )

  const label = text(item.label)
  return (
    <div className="flex-1 flex flex-col min-h-0">
      <div className="px-8 py-2 border-b border-[color:var(--ac-2a2a2a,#2a2a2a)] flex items-center gap-3 text-sm">
        {item.icon && <span aria-hidden="true">{item.icon}</span>}
        {/* Farben wie die Kopfzeile der Addon-Einstellungsseite (AddonWidgetPage), ohne die großen Überschriften-Stile des Themes */}
        <h1 className="m-0 text-[0.9rem] font-semibold"
          style={{ color: 'var(--acf-e8e8e8,#e8e8e8)', fontFamily: 'inherit', fontVariant: 'normal', textTransform: 'none', letterSpacing: 'normal' }}>{label}</h1>
        <a href={item.path} className="ml-auto text-[0.8rem]" style={{ color: 'var(--acf-888888,#888888)' }} title={t('admin.addons.embedOpenFullHint')}>
          {t('admin.addons.embedOpenFull')} ↗
        </a>
      </div>
      <iframe key={item.path} title={label} src={item.path} className="flex-1 w-full border-0 bg-white" />
    </div>
  )
}
