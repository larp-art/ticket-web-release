import { useState } from 'react'
import { useNavigate, Link, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { register } from '../../store/auth'
import type { ApiError } from '../../types'

export default function RegisterPage() {
  const { t } = useTranslation()
  const [searchParams] = useSearchParams()
  const inviteToken = searchParams.get('invite') ?? ''

  const [form, setForm] = useState({ email: '', password: '', firstName: '', lastName: '' })
  const [error, setError] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)
  const navigate = useNavigate()

  if (!inviteToken) {
    return (
      <div className="min-h-screen flex items-center justify-center">
        <div className="bg-[#1a1a1a] p-8 rounded-[8px] w-[360px] border border-[#333] text-center">
          <h1 className="mb-4">{t('auth.register.inviteOnlyTitle')}</h1>
          <p className="text-[#888] text-[length:0.95rem] leading-[1.6]">
            {t('auth.register.inviteOnlyBody')}<br />
            {t('auth.register.inviteOnlyContact')}
          </p>
          <p className="mt-6">
            <Link to="/login" className="text-[#88aaff] text-[length:0.9rem]">← {t('auth.register.backToLogin')}</Link>
          </p>
        </div>
      </div>
    )
  }

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    setLoading(true)
    setError(null)
    try {
      await register(form.email, form.password, form.firstName, form.lastName, inviteToken)
      navigate('/login?registered=1')
    } catch (err: unknown) {
      const msg = (err as ApiError<{ errors?: string[] }>).response?.data?.errors?.[0]
      setError(msg ?? t('auth.register.failed'))
    } finally {
      setLoading(false)
    }
  }

  const field = (key: keyof typeof form, label: string, type = 'text') => (
    <label className="block mb-4">
      <span className="text-[length:0.9rem] text-[#aaa]">{label}</span>
      <input type={type} value={form[key]} onChange={e => setForm(f => ({ ...f, [key]: e.target.value }))}
        required style={inputStyle} />
    </label>
  )

  return (
    <div className="min-h-screen flex items-center justify-center">
      <form onSubmit={handleSubmit}
        className="bg-[#1a1a1a] p-8 rounded-[8px] w-[360px] border border-[#333]">
        <h1 className="mb-2">{t('auth.register.title')}</h1>
        <p className="text-[length:0.82rem] text-[#555] mb-6">{t('auth.register.inviteActive')}</p>

        {error && <div className="text-[#f88] mb-4 text-[length:0.9rem]">{error}</div>}

        {field('firstName', t('auth.register.firstName'))}
        {field('lastName', t('auth.register.lastName'))}
        {field('email', t('auth.register.email'), 'email')}
        {field('password', t('auth.register.password'), 'password')}

        <button type="submit" disabled={loading} style={btnStyle}>
          {loading ? t('auth.register.submitting') : t('auth.register.submit')}
        </button>

        <p className="text-center mt-4 text-[#888] text-[length:0.9rem]">
          {t('auth.register.alreadyRegistered')} <Link to="/login" className="text-[#88aaff]">{t('auth.register.login')}</Link>
        </p>
      </form>
    </div>
  )
}

const inputStyle: React.CSSProperties = {
  display: 'block', width: '100%', marginTop: 4, padding: '0.6rem',
  background: '#0f0f0f', border: '1px solid #444', borderRadius: 4, color: '#e8e8e8', fontSize: '1rem'
}

const btnStyle: React.CSSProperties = {
  width: '100%', padding: '0.75rem', background: '#4466ff',
  color: '#fff', border: 'none', borderRadius: 4, fontSize: '1rem', fontWeight: 600, cursor: 'pointer'
}
