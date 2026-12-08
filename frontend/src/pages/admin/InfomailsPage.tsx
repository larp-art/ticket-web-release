import { Link, useNavigate } from 'react-router-dom'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useEventAccess } from '../../hooks/useEventAccess'
import { useMyPermissions } from '../../hooks/useMyPermissions'
import InfomailSendPage from './InfomailSendPage'

interface TemplateSummary {
  id: string
  name: string
  assignedTicketTypes: string | null
  blockCount: number
}

const btn = 'px-4 py-[6px] bg-[color:var(--ac-232323,#232323)] border border-[color:var(--ac-444444,#444444)] rounded-[7px] text-[color:var(--acf-e0e0e0,#e0e0e0)] text-[13px] font-medium cursor-pointer no-underline hover:bg-[color:var(--ac-2c2c2c,#2c2c2c)]'

/** Vorlagen verwalten (Recht aus der Rollen-Matrix), mit einer Freigabe nur vorhandene verschicken */
export default function InfomailsPage() {
  return useMyPermissions().data?.canManageInfomails ? <InfomailTemplates /> : <InfomailSendPage />
}

function InfomailTemplates() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const hasAdminArea = useEventAccess().staff
  // Löschen nur Admin; wer nur das Recht "Infomails" hat, legt an und bearbeitet
  const isAdmin = !!useMyPermissions().data?.isAdmin

  const { data: templates } = useQuery<TemplateSummary[]>({
    queryKey: ['infomail-templates'],
    queryFn: () => apiClient.get('/infomails/templates').then(r => r.data),
  })

  const createMut = useMutation({
    mutationFn: () => apiClient.post<{ id: string }>('/infomails/templates', { subject: t('admin.infomailEditor.newSubject'), audience: [], blocks: [] }),
    onSuccess: res => { qc.invalidateQueries({ queryKey: ['infomail-templates'] }); navigate(`/admin/infomails/${res.data.id}/edit`) },
  })
  const duplicateMut = useMutation({
    mutationFn: (id: string) => apiClient.post<{ id: string }>(`/infomails/templates/${id}/duplicate`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['infomail-templates'] }),
  })
  const deleteMut = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/infomails/templates/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['infomail-templates'] }),
  })

  return (
    <div className="max-w-[1100px] mx-auto w-full p-4 sm:px-6 sm:py-8">
      {/* Handy: Überschrift in eigener Zeile, darunter Zurück und Neu */}
      <div className="flex flex-wrap items-center gap-3 mb-2">
        {hasAdminArea && <>
          <Link to="/admin/settings" className={btn}>← {t('adminNav.settings')}</Link>
          <div className="hidden md:block w-[2px] h-6 bg-[color:var(--ac-555555,#555555)] rounded-[1px] shrink-0" />
        </>}
        <h1 className="m-0 flex-1 max-md:order-first max-md:basis-full">{t('admin.infomails.title')}</h1>
        <button onClick={() => createMut.mutate()} disabled={createMut.isPending} className={`${btn} font-inherit max-md:ml-auto`}>
          + {t('admin.infomails.newTemplate')}
        </button>
      </div>
      <p className="text-[color:var(--acf-888888,#888888)] text-sm mb-6 max-w-[760px]">{t('admin.infomails.intro')}</p>

      {!templates || templates.length === 0 ? (
        <p className="text-[color:var(--acf-666666,#666666)]">{t('admin.infomails.empty')}</p>
      ) : (
        <div className="flex flex-col gap-2">
          {templates.map(tpl => {
            const audience = (tpl.assignedTicketTypes ?? '').split(',').map(s => s.trim()).filter(Boolean)
            return (
              // Handy: Name und Empfänger oben über die ganze Breite, Knöpfe darunter
              <div key={tpl.id} className="flex flex-wrap md:flex-nowrap items-center gap-3 bg-[color:var(--ac-1a1a1a,#1a1a1a)] border border-[color:var(--ac-333333,#333333)] rounded-lg px-4 py-3">
                <button onClick={() => navigate(`/admin/infomails/${tpl.id}/edit`)}
                  className="flex-1 min-w-0 max-md:basis-full text-left bg-transparent border-0 p-0 cursor-pointer font-inherit">
                  <span className="block font-semibold text-[color:var(--acf-e8e8e8,#e8e8e8)] truncate">{tpl.name}</span>
                  <span className="block text-[color:var(--acf-888888,#888888)] text-[13px] mt-[2px]">
                    {audience.length ? t('admin.infomails.audienceSome', { types: audience.join(' · ') }) : t('admin.infomails.audienceAll')}
                    {' · '}{t('admin.infomails.blockCount', { count: tpl.blockCount })}
                  </span>
                </button>
                <button onClick={() => navigate(`/admin/infomails/${tpl.id}/edit`)} className="px-3 py-1 max-md:py-2 bg-[color:var(--ac-222222,#222222)] text-[color:var(--acf-cccccc,#cccccc)] border border-[color:var(--ac-333333,#333333)] rounded-[5px] cursor-pointer text-[13px]">
                  {t('admin.common.edit')}
                </button>
                <button onClick={() => duplicateMut.mutate(tpl.id)} disabled={duplicateMut.isPending} className="px-3 py-1 max-md:py-2 bg-[color:var(--ac-222222,#222222)] text-[color:var(--acf-cccccc,#cccccc)] border border-[color:var(--ac-333333,#333333)] rounded-[5px] cursor-pointer text-[13px]">
                  {t('admin.infomails.duplicate')}
                </button>
                {isAdmin && (
                  <button onClick={() => { if (confirm(t('admin.infomails.deleteConfirm', { name: tpl.name }))) deleteMut.mutate(tpl.id) }}
                    title={t('admin.infomails.delete')}
                    className="px-[10px] py-1 max-md:py-2 max-md:px-3.5 max-md:ml-auto bg-transparent text-[color:var(--acf-aa5555,#aa5555)] border border-[color:var(--ac-443333,#443333)] rounded-[5px] cursor-pointer text-[13px]">
                    ×
                  </button>
                )}
              </div>
            )
          })}
        </div>
      )}
    </div>
  )
}
