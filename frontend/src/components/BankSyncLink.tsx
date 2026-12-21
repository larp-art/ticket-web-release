import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../api/client'
import { usePluginInstalled } from '../hooks/usePlugins'

// Andockpunkt des Addons "Bankabgleich" (BankSync, eigenes Repo larp-art/addons/bank-api) im Ticketkontingent: Link zur Liste der
// Kontoumsätze mit der Zahl offener Geldeingänge. Unsichtbar, solange das Addon nicht installiert ist oder man keinen Zugang hat.
export default function BankSyncLink({ style }: { style?: React.CSSProperties }) {
  const { t } = useTranslation()
  const installed = usePluginInstalled('BankSync')
  const { data, isError } = useQuery({
    queryKey: ['bank-sync-summary'],
    queryFn: () => apiClient.get<{ openIncoming: number }>('/bank-sync/summary').then(r => r.data),
    enabled: installed,
    retry: false,
    staleTime: 30_000,
  })
  if (!installed || isError || !data) return null
  return (
    <a href="/api/bank-sync/app/" style={style} title={t('admin.eventTickets.bankSyncTitle')}>
      {data.openIncoming > 0 ? t('admin.eventTickets.bankSyncLinkOpen', { count: data.openIncoming }) : t('admin.eventTickets.bankSyncLink')}
    </a>
  )
}
