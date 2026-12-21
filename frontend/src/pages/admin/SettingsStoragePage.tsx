import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { storageSettingsApi, type StorageProvider, type StorageSettings, type StorageSettingsUpdate, type StorageTestResult } from '../../api/storageSettings'
import { useDialogs } from '../../components/ui/DialogProvider'
import { errorText } from '../../utils/errorText'
import { btnCls, inpCls, noAutofill, noAutofillSecret } from './settingsShared'

const quietBtn = 'px-3 py-1.5 bg-transparent border border-border rounded text-sm text-content cursor-pointer disabled:opacity-40 disabled:cursor-default'
const sectionCls = 'bg-surface rounded-lg p-4 sm:p-6 border border-border min-w-0 mb-6'
const labelCls = 'block text-sm font-semibold text-content mb-1'
const hintCls = 'text-[0.78rem] text-muted mt-1 mb-0 max-w-[75ch]'
const STEPS = ['bucket', 'public', 'token', 'account', 'enter', 'test'] as const
const PRIVATE_STEPS = ['bucket', 'token', 'upload', 'gallery', 'move'] as const
const TROUBLE = ['noKey', 'denied', 'invalid', 'empty', 'testSystem'] as const

interface Form {
  provider: StorageProvider | ''
  accountId: string
  endpoint: string
  region: string
  publicBaseUrl: string
  forcePathStyle: boolean
}

const formFrom = (data: StorageSettings): Form => ({
  provider: data.provider ?? '',
  accountId: data.accountId ?? '',
  endpoint: data.endpoint ?? '',
  region: data.region ?? '',
  publicBaseUrl: data.publicBaseUrl ?? '',
  forcePathStyle: data.forcePathStyle ?? true,
})

/** Einstellungen → R2-Buckets: Zugang zum Bildspeicher der Galerien, im laufenden Betrieb änderbar. Leere Felder = Wert aus der
 *  Server-Konfiguration (.env, Secret-Dateien). Die Schlüsselfelder bleiben immer leer: Der Server gibt sie nie zurück. */
export default function SettingsStoragePage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { confirm } = useDialogs()
  const { data, isLoading } = useQuery({ queryKey: ['storage-settings'], queryFn: storageSettingsApi.get })
  const [form, setForm] = useState<Form | null>(null)
  const [accessKey, setAccessKey] = useState('')
  const [secretKey, setSecretKey] = useState('')
  const [testBucket, setTestBucket] = useState('')
  const [testResult, setTestResult] = useState<StorageTestResult | null>(null)

  useEffect(() => { if (data) setForm(formFrom(data)) }, [data])

  const save = useMutation({
    mutationFn: (update: StorageSettingsUpdate) => storageSettingsApi.save(update),
    onSuccess: (saved: StorageSettings) => {
      qc.setQueryData(['storage-settings'], saved)
      setForm(formFrom(saved))
      setAccessKey('')
      setSecretKey('')
    },
  })
  const test = useMutation({
    mutationFn: (settings?: StorageSettingsUpdate) => storageSettingsApi.test(settings, testBucket.trim()),
    onMutate: () => setTestResult(null),
    onSuccess: setTestResult,
    onError: () => setTestResult({ ok: false, error: t('admin.storage.testFailed') }),
  })

  if (isLoading || !data || !form) return <div className="p-8 text-muted">{t('admin.common.loading')}</div>

  const provider: StorageProvider = form.provider || data.server.provider
  const initial = formFrom(data)
  const dirty = JSON.stringify(form) !== JSON.stringify(initial) || accessKey.trim() !== '' || secretKey.trim() !== ''
  const blank = (value: string) => value.trim() || null

  const update = (): StorageSettingsUpdate => ({
    provider: form.provider || null,
    accountId: provider === 'cloudflare' ? blank(form.accountId) : null,
    endpoint: provider === 's3' ? blank(form.endpoint) : null,
    region: provider === 's3' ? blank(form.region) : null,
    publicBaseUrl: blank(form.publicBaseUrl),
    // Nur beim anderen Anbieter und nur, wenn es von der Vorgabe (Bucket im Pfad) abweicht
    forcePathStyle: provider === 's3' && !form.forcePathStyle ? false : null,
    accessKey: accessKey.trim() || undefined,
    secretKey: secretKey.trim() || undefined,
  })
  const set = <K extends keyof Form>(key: K, value: Form[K]) => {
    setForm({ ...form, [key]: value })
    save.reset()
    setTestResult(null)
  }
  const serverHint = (value: string | null) => value ? t('admin.storage.fromServer', { value }) : t('admin.storage.notSetOnServer')

  async function removeKeys() {
    if (!(await confirm({ message: t('admin.storage.removeKeysConfirm'), danger: true }))) return
    save.mutate({ ...update(), accessKey: undefined, secretKey: undefined, clearAccessKey: true, clearSecretKey: true })
  }
  async function resetAll() {
    if (!(await confirm({ message: t('admin.storage.resetConfirm'), danger: true }))) return
    save.mutate({ clearAccessKey: true, clearSecretKey: true })
  }

  const keyState = (stored: boolean, hint: string | null, serverHas: boolean, serverHint: string | null) =>
    stored ? t('admin.storage.keyStored', { hint: hint ?? '…' })
      : serverHas ? t('admin.storage.keyFromServer', { hint: serverHint ?? '…' })
        : t('admin.storage.keyNotSet')

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-fg-muted text-sm">← {t('admin.settings.title')}</Link>
      <h1 className="font-heading my-4 mb-2">{t('admin.storage.title')}</h1>
      <p className="text-[0.85rem] text-muted mb-6 max-w-[75ch]">{t('admin.storage.intro')}</p>

      {/* Stand auf einen Blick */}
      <div className="flex flex-wrap items-center gap-2 mb-2" data-testid="storage-status">
        <span className="px-3 py-1 rounded-full text-[0.8rem] font-semibold text-white" style={{ background: data.effective.configured ? '#15803d' : '#777777' }}>
          {t(data.effective.configured ? 'admin.storage.statusOn' : 'admin.storage.statusOff')}
        </span>
        {data.effective.provider && (
          <span className="px-3 py-1 rounded-full text-[0.8rem] font-semibold border border-border text-content">
            {t(data.effective.provider === 'cloudflare' ? 'admin.storage.providerCloudflare' : 'admin.storage.providerS3')}
          </span>
        )}
        {data.effective.configured && !data.effective.hasKeys && (
          <span className="px-3 py-1 rounded-full text-[0.8rem] font-semibold text-white bg-[#b45309]">{t('admin.storage.statusNoKeys')}</span>
        )}
      </div>
      {data.effective.error && <p className="text-[0.85rem] text-muted mt-0 mb-6 max-w-[75ch]" data-testid="storage-error">{data.effective.error}</p>}
      {!data.effective.error && <div className="mb-6" />}

      <section className={sectionCls}>
        <h2 className="text-[1rem] text-content font-semibold mt-0 mb-1">{t('admin.storage.accessTitle')}</h2>
        <p className="text-[0.8rem] text-muted mt-0 mb-5 max-w-[75ch]">{t('admin.storage.accessIntro')}</p>

        <fieldset className="border-0 p-0 m-0 mb-5">
          <legend className={labelCls}>{t('admin.storage.provider')}</legend>
          {(['', 'cloudflare', 's3'] as const).map(value => (
            <label key={value || 'server'} className="flex items-center gap-2 text-sm text-content mb-1 cursor-pointer">
              <input type="radio" name="storage-provider" checked={form.provider === value} onChange={() => set('provider', value)}
                data-testid={`storage-provider-${value || 'server'}`} />
              <span>
                {value === '' ? t('admin.storage.providerServer', {
                  provider: t(data.server.provider === 'cloudflare' ? 'admin.storage.providerCloudflare' : 'admin.storage.providerS3'),
                }) : t(value === 'cloudflare' ? 'admin.storage.providerCloudflare' : 'admin.storage.providerS3')}
              </span>
            </label>
          ))}
        </fieldset>

        {provider === 'cloudflare' ? (
          <div className="mb-5">
            <label className={labelCls} htmlFor="storage-account">{t('admin.storage.accountId')}</label>
            <input id="storage-account" value={form.accountId} onChange={e => set('accountId', e.target.value)}
              placeholder={data.server.accountId ?? ''} className={`${inpCls} w-full max-w-[420px] font-mono`} {...noAutofill} />
            <p className={hintCls}>{serverHint(data.server.accountId)} {t('admin.storage.accountIdHint')}</p>
          </div>
        ) : (
          <>
            <div className="mb-5">
              <label className={labelCls} htmlFor="storage-endpoint">{t('admin.storage.endpoint')}</label>
              <input id="storage-endpoint" value={form.endpoint} onChange={e => set('endpoint', e.target.value)}
                placeholder={data.server.endpoint ?? 'https://s3.<region>.<anbieter>'} className={`${inpCls} w-full max-w-[520px] font-mono`} {...noAutofill} />
              <p className={hintCls}>{serverHint(data.server.endpoint)} {t('admin.storage.endpointHint')}</p>
            </div>
            <div className="mb-5">
              <label className={labelCls} htmlFor="storage-region">{t('admin.storage.region')}</label>
              <input id="storage-region" value={form.region} onChange={e => set('region', e.target.value)}
                placeholder={data.server.region ?? ''} className={`${inpCls} w-full max-w-[260px] font-mono`} {...noAutofill} />
              <p className={hintCls}>{serverHint(data.server.region)} {t('admin.storage.regionHint')}</p>
            </div>
            <label className="flex items-start gap-2 text-sm text-content mb-5 cursor-pointer">
              <input type="checkbox" className="mt-[0.2rem]" checked={form.forcePathStyle} onChange={e => set('forcePathStyle', e.target.checked)} />
              <span>
                <span className="font-semibold">{t('admin.storage.forcePathStyle')}</span>
                <span className="block text-[0.78rem] text-muted">{t('admin.storage.forcePathStyleHint')}</span>
              </span>
            </label>
          </>
        )}

        <div className="mb-5">
          <label className={labelCls} htmlFor="storage-public">{t('admin.storage.publicBaseUrl')}</label>
          <input id="storage-public" value={form.publicBaseUrl} onChange={e => set('publicBaseUrl', e.target.value)}
            placeholder={data.server.publicBaseUrl ?? 'https://bilder.deine-domain.de'} className={`${inpCls} w-full max-w-[520px] font-mono`} {...noAutofill} />
          <p className={hintCls}>{serverHint(data.server.publicBaseUrl)} {t('admin.storage.publicBaseUrlHint')}</p>
        </div>

        <div className="mb-5">
          <label className={labelCls} htmlFor="storage-access-key">{t('admin.storage.accessKey')}</label>
          <p className="text-[0.8rem] text-muted mt-0 mb-2" data-testid="storage-access-key-state">
            {keyState(data.hasAccessKey, data.accessKeyHint, data.server.hasAccessKey, data.server.accessKeyHint)}
          </p>
          <input id="storage-access-key" type="password" value={accessKey} onChange={e => { setAccessKey(e.target.value); save.reset(); setTestResult(null) }}
            placeholder={t(data.hasAccessKey ? 'admin.storage.keepPlaceholder' : 'admin.storage.keyPlaceholder')}
            className={`${inpCls} w-full max-w-[420px] font-mono`} {...noAutofillSecret} />
        </div>

        <div className="mb-5">
          <label className={labelCls} htmlFor="storage-secret-key">{t('admin.storage.secretKey')}</label>
          <p className="text-[0.8rem] text-muted mt-0 mb-2" data-testid="storage-secret-key-state">
            {keyState(data.hasSecretKey, null, data.server.hasSecretKey, null)}
          </p>
          <div className="flex items-center gap-3 flex-wrap">
            <input id="storage-secret-key" type="password" value={secretKey} onChange={e => { setSecretKey(e.target.value); save.reset(); setTestResult(null) }}
              placeholder={t(data.hasSecretKey ? 'admin.storage.keepPlaceholder' : 'admin.storage.keyPlaceholder')}
              className={`${inpCls} w-full max-w-[420px] font-mono`} {...noAutofillSecret} />
            {(data.hasAccessKey || data.hasSecretKey) && (
              <button type="button" onClick={removeKeys} disabled={save.isPending} className="text-[0.78rem] text-fg-danger underline bg-transparent border-0 cursor-pointer">
                {t('admin.storage.removeKeys')}
              </button>
            )}
          </div>
          <p className={hintCls}>{t('admin.storage.keysHint')}</p>
        </div>

        <div className="flex gap-3 items-center flex-wrap">
          <button type="button" className={`${btnCls} disabled:opacity-50 disabled:cursor-default`} disabled={!dirty || save.isPending}
            onClick={() => save.mutate(update())} data-testid="storage-save">
            {save.isPending ? t('admin.settings.saving') : t('admin.settings.save')}
          </button>
          {save.isSuccess && !dirty && (
            <span className="bg-[#1a6b1a] text-white text-[length:0.78rem] py-[0.2rem] px-[0.6rem] rounded-[12px] font-semibold">✓ {t('admin.settings.saved')}</span>
          )}
          {data.provider !== null || data.accountId !== null || data.endpoint !== null || data.publicBaseUrl !== null || data.hasAccessKey || data.hasSecretKey ? (
            <button type="button" className="text-[0.78rem] text-muted underline bg-transparent border-0 cursor-pointer" onClick={resetAll} disabled={save.isPending}>
              {t('admin.storage.reset')}
            </button>
          ) : null}
        </div>
        {save.isError && <p className="text-[0.85rem] text-fg-danger mt-3 mb-0" role="alert">{errorText(save.error) ?? t('admin.storage.saveFailed')}</p>}
      </section>

      <section className={sectionCls}>
        <h2 className="text-[1rem] text-content font-semibold mt-0 mb-1">{t('admin.storage.bucketsTitle')}</h2>
        <p className="text-[0.8rem] text-muted mt-0 mb-4 max-w-[75ch]">{t('admin.storage.bucketsIntro')}</p>
        {data.buckets.length === 0 ? (
          <p className="text-sm text-muted m-0 mb-4">{t('admin.storage.bucketsNone')}</p>
        ) : (
          <table className="w-full max-w-[640px] text-sm mb-4 border-collapse" data-testid="storage-buckets">
            <thead>
              <tr className="text-left text-muted text-[0.78rem]">
                <th className="py-1 pr-4 font-semibold">{t('admin.storage.bucket')}</th>
                <th className="py-1 pr-4 font-semibold">{t('admin.storage.galleries')}</th>
                <th className="py-1 font-semibold">{t('admin.storage.access')}</th>
              </tr>
            </thead>
            <tbody>
              {data.buckets.map(b => {
                const result = testResult?.buckets?.find(r => r.name === b.name)
                return (
                  <tr key={b.name} className="border-t border-border align-top">
                    <td className="py-2 pr-4 font-mono [overflow-wrap:anywhere]">{b.name}</td>
                    <td className="py-2 pr-4">{b.galleries}</td>
                    <td className="py-2">
                      {b.privateGalleries === 0 ? t('admin.storage.bucketPublic')
                        : b.privateGalleries === b.galleries ? t('admin.storage.bucketPrivate')
                          : t('admin.storage.bucketMixed', { count: b.privateGalleries })}
                      {result && (
                        <span className={`block text-[0.78rem] ${result.ok ? 'text-[#1a6b1a]' : 'text-fg-danger'}`}>
                          {result.ok ? `✓ ${t('admin.storage.bucketOk')}` : `✗ ${result.error ?? ''}`}
                        </span>
                      )}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        )}

        <div className="flex gap-3 items-end flex-wrap">
          <div>
            <label className={labelCls} htmlFor="storage-test-bucket">{t('admin.storage.testBucket')}</label>
            <input id="storage-test-bucket" value={testBucket} onChange={e => { setTestBucket(e.target.value); setTestResult(null) }}
              placeholder={data.buckets[0]?.name ?? ''} className={`${inpCls} w-[260px] font-mono`} {...noAutofill} />
          </div>
          <button type="button" className={quietBtn} disabled={test.isPending} data-testid="storage-test"
            onClick={() => test.mutate(dirty ? update() : undefined)}>
            {test.isPending ? t('admin.storage.testing') : t(dirty ? 'admin.storage.testEntered' : 'admin.storage.test')}
          </button>
        </div>
        <p className={hintCls}>{t('admin.storage.testHint')}</p>

        {testResult && (
          <div className="mt-4 px-4 py-3 rounded border text-sm" role="status" data-testid="storage-test-result"
            style={testResult.ok
              ? { background: '#f0faf0', borderColor: '#7abf7a', color: '#1a6b1a' }
              : { background: '#fff0f0', borderColor: '#e0c0c0', color: '#882222' }}>
            {testResult.error && <p className="m-0">✗ {testResult.error}</p>}
            {testResult.buckets?.filter(b => !data.buckets.some(d => d.name === b.name)).map(b => (
              <p key={b.name} className="m-0">{b.ok ? '✓' : '✗'} <span className="font-mono">{b.name}</span>: {b.ok ? t('admin.storage.bucketOk') : b.error}</p>
            ))}
            {testResult.buckets && (
              <p className="m-0 font-semibold">
                {testResult.buckets.every(b => b.ok) ? `✓ ${t('admin.storage.testBucketsOk')}` : `✗ ${t('admin.storage.testBucketsFailed')}`}
              </p>
            )}
            {testResult.publicCheck && testResult.publicCheck.ok !== null && (
              <p className="m-0 mt-1 [overflow-wrap:anywhere]">
                {testResult.publicCheck.ok
                  ? `✓ ${t('admin.storage.publicOk')}`
                  : `✗ ${t('admin.storage.publicFailed', { url: testResult.publicCheck.url ?? '', error: testResult.publicCheck.error ?? '' })}`}
              </p>
            )}
            {testResult.publicCheck && testResult.publicCheck.ok === null && testResult.buckets && (
              <p className="m-0 mt-1">{t('admin.storage.publicNothing')}</p>
            )}
            {dirty && testResult.buckets && <p className="m-0 mt-1">{t('admin.storage.testNotSavedYet')}</p>}
          </div>
        )}
      </section>

      <section className={sectionCls}>
        <h2 className="text-[1rem] text-content font-semibold mt-0 mb-2">{t('admin.storage.stepsTitle')}</h2>
        <ol className="m-0 pl-5 text-[0.88rem] text-content max-w-[80ch] flex flex-col gap-2">
          {STEPS.map(step => <li key={step}>{t(`admin.storage.steps.${step}`)}</li>)}
        </ol>
        <h2 className="text-[1rem] text-content font-semibold mt-6 mb-2">{t('admin.storage.privateTitle')}</h2>
        <ol className="m-0 pl-5 text-[0.88rem] text-content max-w-[80ch] flex flex-col gap-2">
          {PRIVATE_STEPS.map(step => <li key={step}>{t(`admin.storage.privateSteps.${step}`)}</li>)}
        </ol>
        <h2 className="text-[1rem] text-content font-semibold mt-6 mb-2">{t('admin.storage.troubleTitle')}</h2>
        <ul className="m-0 pl-5 text-[0.88rem] text-content max-w-[80ch] flex flex-col gap-2">
          {TROUBLE.map(item => <li key={item}>{t(`admin.storage.trouble.${item}`)}</li>)}
        </ul>
        <p className="text-[0.8rem] text-muted mt-4 mb-0 max-w-[80ch]">{t('admin.storage.notes')}</p>
      </section>
    </div>
  )
}
