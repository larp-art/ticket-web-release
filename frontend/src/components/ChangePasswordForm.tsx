import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../api/client'
import type { ApiError } from '../types'

interface ChangePasswordFormProps {
  onSuccess: (token: string) => void
  submitLabel?: string
}

export default function ChangePasswordForm({ onSuccess, submitLabel }: ChangePasswordFormProps) {
  const { t } = useTranslation()
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [confirm, setConfirm] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    if (next !== confirm) {
      setError(t('auth.changePassword.mismatch'))
      return
    }
    setLoading(true)
    setError(null)
    try {
      const res = await apiClient.post<{ token: string }>('/auth/change-password', {
        currentPassword: current,
        newPassword: next,
      })
      setCurrent('')
      setNext('')
      setConfirm('')
      onSuccess(res.data.token)
    } catch (err: unknown) {
      const msgs = (err as ApiError<{ errors?: string[] }>).response?.data?.errors
      setError(msgs?.join(' ') ?? t('auth.changePassword.failed'))
    } finally {
      setLoading(false)
    }
  }

  return (
    <form onSubmit={handleSubmit}>
      {error && <div className="text-red mb-4 text-sm">{error}</div>}

      <label className="block mb-4">
        <span className="text-[0.85rem] text-muted">{t('auth.changePassword.currentPassword')}</span>
        <input type="password" value={current} onChange={e => setCurrent(e.target.value)}
          required autoComplete="current-password"
          className="block w-full mt-1 px-[0.6rem] py-[0.6rem] bg-bg border border-border rounded text-content text-base" />
      </label>

      <label className="block mb-4">
        <span className="text-[0.85rem] text-muted">{t('auth.changePassword.newPassword')}</span>
        <input type="password" value={next} onChange={e => setNext(e.target.value)}
          required minLength={8} autoComplete="new-password"
          className="block w-full mt-1 px-[0.6rem] py-[0.6rem] bg-bg border border-border rounded text-content text-base" />
      </label>

      <label className="block mb-6">
        <span className="text-[0.85rem] text-muted">{t('auth.changePassword.confirmNewPassword')}</span>
        <input type="password" value={confirm} onChange={e => setConfirm(e.target.value)}
          required minLength={8} autoComplete="new-password"
          className="block w-full mt-1 px-[0.6rem] py-[0.6rem] bg-bg border border-border rounded text-content text-base" />
      </label>

      <button type="submit" disabled={loading}
        className="w-full py-3 bg-red text-white border-0 rounded text-base font-semibold font-heading cursor-pointer disabled:opacity-70">
        {loading ? t('auth.changePassword.submitting') : (submitLabel ?? t('auth.changePassword.submit'))}
      </button>
    </form>
  )
}
