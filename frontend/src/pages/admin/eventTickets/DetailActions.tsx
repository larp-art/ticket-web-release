import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../../api/client'
import { errorText } from '../../../utils/errorText'
import { useDialogs } from '../../../components/ui/DialogProvider'
import type { EventRegistration } from '../../../types/registration'
import { downloadInvoicePdf } from '../pdf/invoicePdf'
import type { InvoiceData } from '../pdf/types'
import { useTickets } from './ticketsContext'
import { downloadBlob } from './helpers'
import { INVOICEABLE_STATUSES } from './constants'

const btn = 'px-2.5 py-1 rounded text-[0.78rem] whitespace-nowrap font-semibold cursor-pointer'

/** Knopfleiste einer aufgeklappten Anmeldung: Rechnung/Quittung, Mails, Löschen/Wiederherstellen, Bearbeiten, Datenauskunft */
export function DetailActions({ reg }: { reg: EventRegistration }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { alert } = useDialogs()
  const { slug, rights, invoiceFlags, mutations: { restore }, askDelete, openEdit } = useTickets()
  const [paymentSent, setPaymentSent] = useState(false)
  const [paymentError, setPaymentError] = useState<string | null>(null)
  const [emailSentLabel, setEmailSentLabel] = useState<string | null>(null)
  const [pdfBusy, setPdfBusy] = useState<'invoice' | 'receipt' | null>(null)
  const [pdfError, setPdfError] = useState<string | null>(null)
  const [dataExportBusy, setDataExportBusy] = useState(false)

  const paymentRequest = useMutation({
    mutationFn: (id: string) =>
      apiClient.post(`/events/${slug}/registrations/${id}/resend-payment-request`),
    onSuccess: (_, id) => {
      setPaymentSent(true)
      setPaymentError(null)
      // Die erste Zahlungsaufforderung startet die Zahlungsfrist, im Mail-Protokoll steht sie sofort
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      qc.invalidateQueries({ queryKey: ['registration-mails', slug, id] })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
      setTimeout(() => setPaymentSent(false), 3000)
    },
    onError: (err: unknown) => {
      setPaymentError(errorText(err) ?? t('admin.eventTickets.queueFailed'))
      setTimeout(() => setPaymentError(null), 5000)
    },
  })
  // Bestätigung erneut senden bzw. Bewerbung anfordern: Mail kommt in den Postausgang
  const queuedMail = (path: string, label: string) => ({
    mutationFn: (id: string) => apiClient.post(`/events/${slug}/registrations/${id}/${path}`),
    onSuccess: () => {
      setEmailSentLabel(label)
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
      setTimeout(() => setEmailSentLabel(null), 3000)
    },
  })
  const resendConfirmation = useMutation(queuedMail('resend-confirmation', t('admin.eventTickets.confirmationQueued')))
  const requestApplication = useMutation(queuedMail('request-application', t('admin.eventTickets.applicationRequestQueued')))

  async function downloadDocument(kind: 'invoice' | 'receipt') {
    setPdfBusy(kind)
    setPdfError(null)
    try {
      const url = `/events/${slug}/registrations/${reg.id}/${kind}`
      const res = kind === 'invoice' ? await apiClient.post<InvoiceData>(url) : await apiClient.get<InvoiceData>(url)
      await downloadInvoicePdf(res.data)
      // Die Rechnungsnummer steht danach an der Anmeldung
      if (kind === 'invoice') qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
    } catch (err: unknown) {
      setPdfError(errorText(err) ?? t('admin.eventTickets.pdfFailed'))
    } finally {
      setPdfBusy(null)
    }
  }

  // DSGVO-Auskunft zur Adresse eines Tickets (alle Veranstaltungen, Konto, Mails) — der Server protokolliert jeden Export
  async function handleDataExport() {
    setDataExportBusy(true)
    try {
      const res = await apiClient.get(`/events/${slug}/registrations/${reg.id}/data-export`, { responseType: 'blob' })
      downloadBlob(res.data as Blob, t('admin.eventTickets.fileDataExport', { name: reg.lastName.toLowerCase().replace(/[^a-z0-9]+/g, '-'), date: new Date().toISOString().slice(0, 10) }))
    } catch {
      void alert(t('admin.eventTickets.dataExportFailed'))
    } finally {
      setDataExportBusy(false)
    }
  }

  const canPay = !reg.isDeleted && rights.canChangePayment(reg.participantCategoryId)
  return (
    <div className="flex justify-start md:justify-end items-center gap-1.5 mb-3 flex-wrap">
      {paymentSent && (
        <span className="text-[0.8rem] text-fg-success-soft">{t('admin.eventTickets.queuedInOutbox')}</span>
      )}
      {emailSentLabel && (
        <span className="text-[0.8rem] text-fg-success-soft">{emailSentLabel}</span>
      )}
      {paymentError && (
        <span className="text-[0.8rem] text-fg-danger">{paymentError}</span>
      )}
      {pdfError && <span className="text-[0.8rem] text-fg-danger">{pdfError}</span>}
      {canPay && invoiceFlags?.invoicesEnabled && (reg.invoiceNumber || INVOICEABLE_STATUSES.includes(reg.status)) && (
        <button
          onClick={e => { e.stopPropagation(); void downloadDocument('invoice') }}
          disabled={pdfBusy !== null}
          title={reg.invoiceNumber ? t('admin.eventTickets.invoiceNumberTooltip', { number: reg.invoiceNumber }) : t('admin.eventTickets.invoiceNewTooltip')}
          className={`${btn} bg-ac-raised border border-ac-fill-dim text-fg-strong disabled:opacity-50`}>
          {pdfBusy === 'invoice' ? t('admin.eventTickets.pdfGenerating') : t('admin.eventTickets.invoicePdf')}
        </button>
      )}
      {canPay && invoiceFlags?.receiptsEnabled && (reg.paidAmount ?? 0) > 0 && (
        <button
          onClick={e => { e.stopPropagation(); void downloadDocument('receipt') }}
          disabled={pdfBusy !== null}
          className={`${btn} bg-ac-raised border border-ac-fill-dim text-fg-strong disabled:opacity-50`}>
          {pdfBusy === 'receipt' ? t('admin.eventTickets.pdfGenerating') : t('admin.eventTickets.receiptPdf')}
        </button>
      )}
      {rights.canWrite && (
        <>
          <button
            onClick={e => { e.stopPropagation(); resendConfirmation.mutate(reg.id) }}
            disabled={resendConfirmation.isPending}
            className={`${btn} bg-ac-info-bg border border-ac-info-line text-fg-info disabled:opacity-50`}>
            {t('admin.eventTickets.resendConfirmation')}
          </button>
          <button
            onClick={e => { e.stopPropagation(); requestApplication.mutate(reg.id) }}
            disabled={requestApplication.isPending}
            className={`${btn} bg-ac-violet-bg border border-ac-violet-line text-fg-violet disabled:opacity-50`}>
            {t('admin.eventTickets.requestApplication')}
          </button>
          <button
            onClick={e => { e.stopPropagation(); paymentRequest.mutate(reg.id) }}
            disabled={paymentRequest.isPending}
            className={`${btn} bg-ac-warning-bg border border-ac-warning-line text-fg-warning disabled:opacity-50`}>
            {t('admin.eventTickets.sendPaymentRequest')}
          </button>
          {reg.isDeleted ? (
            <button
              onClick={e => { e.stopPropagation(); restore.mutate(reg.id) }}
              disabled={restore.isPending && restore.variables === reg.id}
              className={`${btn} bg-ac-success-bg border border-ac-success-strong text-fg-success-bright disabled:opacity-50`}>
              {t('admin.eventTickets.restore')}
            </button>
          ) : (
            <button onClick={e => { e.stopPropagation(); askDelete(reg.id) }}
              className={`${btn} bg-ac-danger-bg border border-ac-danger-deep text-fg-danger`}>
              {t('admin.eventTickets.delete')}
            </button>
          )}
          <button onClick={e => { e.stopPropagation(); openEdit(reg.id) }}
            className={`${btn} bg-ac-info-bg-strong border border-ac-info-strong text-fg-info`}>
            {t('admin.eventTickets.edit')}
          </button>
        </>
      )}
      {/* Wie der Server: Rolle mit Schreibzugriff und "Bestätigen & Stornieren (alle)" oder Admin */}
      {rights.canWrite && rights.canExportData && (
        <button onClick={e => { e.stopPropagation(); void handleDataExport() }}
          disabled={dataExportBusy}
          title={t('admin.eventTickets.dataExportHint')}
          className={`${btn} bg-ac-raised border border-ac-line-strong text-fg-normal disabled:opacity-50`}>
          {t('admin.eventTickets.dataExport')}
        </button>
      )}
    </div>
  )
}
