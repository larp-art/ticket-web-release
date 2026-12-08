import { useQuery } from '@tanstack/react-query'
import { Link, useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'

interface PluginInfo {
  key: string
  displayName: string
  adminWidgetPath: string | null
}

// Generische Anzeige eines Plugin-Addons — kennt nur AdminWidgetPath (siehe
// LarpArt.PluginContracts.IPluginModule), nie den Inhalt der Seite dahinter. Der Token wird als
// Query-Parameter mitgegeben, weil ein simples <iframe src="..."> keinen Authorization-Header
// mitschicken kann (siehe Program.cs, JwtBearerEvents.OnMessageReceived).
export default function AddonWidgetPage() {
  const { t } = useTranslation()
  const { key } = useParams<{ key: string }>()
  const { data: plugins } = useQuery({
    queryKey: ['admin-plugins'],
    queryFn: () => apiClient.get<PluginInfo[]>('/admin/plugins').then(r => r.data),
  })

  const plugin = plugins?.find(p => p.key === key)
  const token = localStorage.getItem('auth_token') ?? ''

  return (
    <div className="w-full h-[calc(100vh-64px)] flex flex-col">
      <div className="px-4 sm:px-8 py-3 border-b border-[color:var(--ac-2a2a2a,#2a2a2a)] flex items-center gap-4">
        <Link to="/admin/addons" className="text-[color:var(--acf-888888,#888888)] text-sm">{t('admin.addons.backToAddons')}</Link>
        <span className="text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm font-semibold">{plugin?.displayName ?? key}</span>
      </div>
      {plugin?.adminWidgetPath ? (
        <iframe
          title={plugin.displayName}
          src={`${plugin.adminWidgetPath}?access_token=${encodeURIComponent(token)}`}
          className="flex-1 border-0 bg-white"
        />
      ) : (
        <p className="p-4 sm:p-8 text-[color:var(--acf-888888,#888888)] text-sm">{t('admin.addons.noWidget')}</p>
      )}
    </div>
  )
}
