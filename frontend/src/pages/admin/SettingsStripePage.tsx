import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { stripeSettingsApi, type StripeSettings, type StripeSettingsUpdate, type StripeTestResult } from '../../api/stripeSettings'
import { useDialogs } from '../../components/ui/DialogProvider'
import { errorText } from '../../utils/errorText'
import { btnCls, inpCls, noAutofillSecret } from './settingsShared'

const quietBtn = 'px-3 py-1.5 bg-transparent border border-border rounded text-sm text-content cursor-pointer disabled:opacity-40 disabled:cursor-default'
const sectionCls = 'bg-surface rounded-lg p-4 sm:p-6 border border-border min-w-0 mb-6'
const STEPS = ['account', 'key', 'webhook', 'secret', 'enable', 'event'] as const

/** Einstellungen → Online-Zahlung (Stripe): Schalter, geheimer Schlüssel, Webhook und Verbindungstest. Die Felder für die
 *  Geheimnisse bleiben immer leer: Der Server gibt sie nie zurück, nur ob sie gesetzt sind. */
export default function SettingsStripePage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { confirm } = useDialogs()
  const { data, isLoading } = useQuery({ queryKey: ['stripe-settings'], queryFn: stripeSettingsApi.get })
  const [enabled, setEnabled] = useState(false)
  const [secretKey, setSecretKey] = useState('')
  const [webhookSecret, setWebhookSecret] = useState('')
  const [copied, setCopied] = useState(false)
  const [testResult, setTestResult] = useState<StripeTestResult | null>(null)

  useEffect(() => { if (data) setEnabled(data.enabled) }, [data])

  const save = useMutation({
    mutationFn: (update: StripeSettingsUpdate) => stripeSettingsApi.save(update),
    onSuccess: (saved: StripeSettings) => {
      qc.setQueryData(['stripe-settings'], saved)
      qc.invalidateQueries({ queryKey: ['stripe-available'] })
      setEnabled(saved.enabled)
      setSecretKey('')
      setWebhookSecret('')
    },
  })
  const test = useMutation({
    mutationFn: () => stripeSettingsApi.test(secretKey.trim() || undefined),
    onMutate: () => setTestResult(null),
    onSuccess: setTestResult,
    onError: () => setTestResult({ ok: false, error: t('admin.stripe.testFailed') }),
  })

  if (isLoading || !data) return <div className="p-8 text-muted">{t('admin.common.loading')}</div>

  const hasKey = data.hasSecretKey || secretKey.trim() !== ''
  const dirty = enabled !== data.enabled || secretKey.trim() !== '' || webhookSecret.trim() !== ''
  const change = () => save.reset()

  async function removeKey() {
    if (!(await confirm({ message: t('admin.stripe.removeKeyConfirm'), danger: true }))) return
    save.mutate({ enabled: false, clearSecretKey: true })
  }
  async function removeWebhookSecret() {
    if (!(await confirm({ message: t('admin.stripe.removeWebhookSecretConfirm'), danger: true }))) return
    save.mutate({ enabled: data!.enabled, clearWebhookSecret: true })
  }
  async function copyUrl() {
    try { await navigator.clipboard?.writeText(data!.webhookUrl); setCopied(true) } catch { setCopied(false) }
  }

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-fg-muted text-sm">← {t('admin.settings.title')}</Link>
      <h1 className="font-heading my-4 mb-2">{t('admin.stripe.title')}</h1>
      <p className="text-[0.85rem] text-muted mb-6 max-w-[75ch]">{t('admin.stripe.intro')}</p>
      {!data.licensed && (
        <p className="text-[0.85rem] mb-6 max-w-[75ch] px-4 py-3 rounded border border-[#e0b35a] bg-[#fdf3dc] text-[#5c4100]" role="status"
          data-testid="stripe-unlicensed">
          {t('admin.stripe.notLicensed')}
        </p>
      )}

      {/* Stand auf einen Blick; Test- oder Live-Modus deutlich */}
      <div className="flex flex-wrap items-center gap-2 mb-6" data-testid="stripe-status">
        <span className="px-3 py-1 rounded-full text-[0.8rem] font-semibold text-white" style={{ background: data.enabled ? '#15803d' : '#777777' }}>
          {t(data.enabled ? 'admin.stripe.statusOn' : data.hasSecretKey ? 'admin.stripe.statusOff' : 'admin.stripe.statusNotSetUp')}
        </span>
        {data.hasSecretKey && (
          <span className="px-3 py-1 rounded-full text-[0.8rem] font-semibold text-white" style={{ background: data.liveMode ? '#b91c1c' : '#b45309' }}
            data-testid="stripe-mode">
            {t(data.liveMode ? 'admin.stripe.modeLive' : 'admin.stripe.modeTest')}
          </span>
        )}
        {data.hasSecretKey && !data.hasWebhookSecret && (
          <span className="px-3 py-1 rounded-full text-[0.8rem] font-semibold text-white bg-[#b45309]">{t('admin.stripe.statusNoWebhook')}</span>
        )}
      </div>

      <section className={sectionCls}>
        <h2 className="text-[1rem] text-content font-semibold mt-0 mb-4">{t('admin.stripe.accessTitle')}</h2>

        <label className="flex items-start gap-2 text-sm text-content mb-1 cursor-pointer">
          <input type="checkbox" className="mt-[0.2rem]" checked={enabled} disabled={!hasKey && !enabled}
            onChange={e => { setEnabled(e.target.checked); change() }} data-testid="stripe-enabled" />
          <span className="font-semibold">{t('admin.stripe.enabled')}</span>
        </label>
        <p className="text-[0.8rem] text-muted mt-0 mb-5 ml-6">{t(hasKey ? 'admin.stripe.enabledHint' : 'admin.stripe.enabledNeedsKey')}</p>

        <div className="mb-5">
          <p className="text-sm font-semibold text-content mb-1">{t('admin.stripe.secretKey')}</p>
          <p className="text-[0.8rem] text-muted mb-2" data-testid="stripe-key-state">
            {data.secretKeyFromConfig
              ? t('admin.stripe.secretKeyFromConfig', { hint: data.keyHint ?? '' })
              : data.hasSecretKey ? t('admin.stripe.secretKeyStored', { hint: data.keyHint ?? '' }) : t('admin.stripe.secretKeyNotSet')}
          </p>
          <div className="flex items-center gap-3 flex-wrap">
            <input type="password" value={secretKey} onChange={e => { setSecretKey(e.target.value); change(); setTestResult(null) }}
              placeholder={t(data.hasSecretKey ? 'admin.stripe.keepPlaceholder' : 'admin.stripe.secretKeyPlaceholder')}
              aria-label={t('admin.stripe.secretKey')} className={`${inpCls} w-full max-w-[420px] font-mono`} {...noAutofillSecret} />
            {data.hasSecretKey && !data.secretKeyFromConfig && (
              <button type="button" onClick={removeKey} disabled={save.isPending} className="text-[0.78rem] text-fg-danger underline bg-transparent border-0 cursor-pointer">
                {t('admin.stripe.removeKey')}
              </button>
            )}
          </div>
          <p className="text-[0.78rem] text-muted mt-2 mb-0 max-w-[75ch]">{t('admin.stripe.secretKeyHint')}</p>
        </div>

        <div className="mb-5">
          <p className="text-sm font-semibold text-content mb-1">{t('admin.stripe.webhookSecret')}</p>
          <p className="text-[0.8rem] text-muted mb-2" data-testid="stripe-webhook-state">
            {data.webhookSecretFromConfig
              ? t('admin.stripe.webhookSecretFromConfig')
              : data.hasWebhookSecret ? t('admin.stripe.webhookSecretStored') : t('admin.stripe.webhookSecretNotSet')}
          </p>
          <div className="flex items-center gap-3 flex-wrap">
            <input type="password" value={webhookSecret} onChange={e => { setWebhookSecret(e.target.value); change() }}
              placeholder={t(data.hasWebhookSecret ? 'admin.stripe.keepPlaceholder' : 'admin.stripe.webhookSecretPlaceholder')}
              aria-label={t('admin.stripe.webhookSecret')} className={`${inpCls} w-full max-w-[420px] font-mono`} {...noAutofillSecret} />
            {data.hasWebhookSecret && !data.webhookSecretFromConfig && (
              <button type="button" onClick={removeWebhookSecret} disabled={save.isPending} className="text-[0.78rem] text-fg-danger underline bg-transparent border-0 cursor-pointer">
                {t('admin.stripe.removeWebhookSecret')}
              </button>
            )}
          </div>
          <p className="text-[0.78rem] text-muted mt-2 mb-0 max-w-[75ch]">{t('admin.stripe.webhookSecretHint')}</p>
        </div>

        <div className="flex gap-3 items-center flex-wrap">
          <button type="button" className={`${btnCls} disabled:opacity-50 disabled:cursor-default`} disabled={!dirty || save.isPending}
            onClick={() => save.mutate({ enabled, secretKey: secretKey.trim() || undefined, webhookSecret: webhookSecret.trim() || undefined })}
            data-testid="stripe-save">
            {save.isPending ? t('admin.settings.saving') : t('admin.settings.save')}
          </button>
          <button type="button" className={quietBtn} disabled={!hasKey || test.isPending} onClick={() => test.mutate()} data-testid="stripe-test">
            {test.isPending ? t('admin.stripe.testing') : t('admin.stripe.test')}
          </button>
          {save.isSuccess && !dirty && (
            <span className="bg-[#1a6b1a] text-white text-[length:0.78rem] py-[0.2rem] px-[0.6rem] rounded-[12px] font-semibold">✓ {t('admin.settings.saved')}</span>
          )}
        </div>
        {save.isError && <p className="text-[0.85rem] text-fg-danger mt-3 mb-0" role="alert">{errorText(save.error) ?? t('admin.stripe.saveFailed')}</p>}

        {testResult && (
          <div className="mt-4 px-4 py-3 rounded border text-sm" role="status" data-testid="stripe-test-result"
            style={testResult.ok
              ? { background: '#f0faf0', borderColor: '#7abf7a', color: '#1a6b1a' }
              : { background: '#fff0f0', borderColor: '#e0c0c0', color: '#882222' }}>
            {testResult.ok ? (
              <>
                <p className="m-0 font-semibold">✓ {t('admin.stripe.testOk', { account: testResult.accountName ?? '' })}</p>
                <p className="m-0 mt-1 font-semibold">{t(testResult.liveMode ? 'admin.stripe.testModeLive' : 'admin.stripe.testModeTest')}</p>
                {testResult.chargesEnabled === false && <p className="m-0 mt-1 text-[#882222]">{t('admin.stripe.testChargesDisabled')}</p>}
                {secretKey.trim() !== '' && <p className="m-0 mt-1">{t('admin.stripe.testNotSavedYet')}</p>}
              </>
            ) : (
              <p className="m-0">✗ {t('admin.stripe.testError', { error: testResult.error ?? '' })}</p>
            )}
          </div>
        )}
      </section>

      <section className={sectionCls}>
        <h2 className="text-[1rem] text-content font-semibold mt-0 mb-2">{t('admin.stripe.webhookTitle')}</h2>
        <p className="text-[0.85rem] text-muted mt-0 mb-3 max-w-[75ch]">{t('admin.stripe.webhookIntro')}</p>
        <p className="text-sm font-semibold text-content mb-1">{t('admin.stripe.webhookUrl')}</p>
        <div className="flex items-center gap-3 flex-wrap mb-4">
          <code className="font-mono text-[0.85rem] px-2 py-1 rounded bg-ac-raised border border-ac-line-strong [overflow-wrap:anywhere]" data-testid="stripe-webhook-url">
            {data.webhookUrl}
          </code>
          <button type="button" className={quietBtn} onClick={copyUrl}>{t(copied ? 'admin.stripe.copied' : 'admin.stripe.copy')}</button>
        </div>
        <p className="text-sm font-semibold text-content mb-1">{t('admin.stripe.webhookEvents')}</p>
        <ul className="m-0 mb-3 pl-5 text-[0.85rem] text-content">
          {data.webhookEvents.map(name => <li key={name}><code className="font-mono">{name}</code></li>)}
        </ul>
        <p className="text-[0.8rem] text-muted m-0 max-w-[75ch]">{t('admin.stripe.webhookWhy')}</p>
      </section>

      <section className={sectionCls}>
        <h2 className="text-[1rem] text-content font-semibold mt-0 mb-2">{t('admin.stripe.stepsTitle')}</h2>
        <ol className="m-0 pl-5 text-[0.88rem] text-content max-w-[80ch] flex flex-col gap-2">
          {STEPS.map(step => <li key={step}>{t(`admin.stripe.steps.${step}`)}</li>)}
        </ol>
        <p className="text-[0.8rem] text-muted mt-4 mb-0 max-w-[80ch]">{t('admin.stripe.notes')}</p>
      </section>
    </div>
  )
}
