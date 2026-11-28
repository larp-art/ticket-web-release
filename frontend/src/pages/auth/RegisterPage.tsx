import { useState } from 'react'
import { useNavigate, Link, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { register } from '../../store/auth'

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
      <div style={{ minHeight: '100vh', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
        <div style={{ background: '#1a1a1a', padding: '2rem', borderRadius: 8, width: 360, border: '1px solid #333', textAlign: 'center' }}>
          <h1 style={{ marginBottom: '1rem' }}>{t('auth.register.inviteOnlyTitle')}</h1>
          <p style={{ color: '#888', fontSize: '0.95rem', lineHeight: 1.6 }}>
            {t('auth.register.inviteOnlyBody')}<br />
            {t('auth.register.inviteOnlyContact')}
          </p>
          <p style={{ marginTop: '1.5rem' }}>
            <Link to="/login" style={{ color: '#88aaff', fontSize: '0.9rem' }}>← {t('auth.register.backToLogin')}</Link>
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
      const msg = (err as { response?: { data?: { errors?: string[] } } })?.response?.data?.errors?.[0]
      setError(msg ?? t('auth.register.failed'))
    } finally {
      setLoading(false)
    }
  }

  const field = (key: keyof typeof form, label: string, type = 'text') => (
    <label style={{ display: 'block', marginBottom: '1rem' }}>
      <span style={{ fontSize: '0.9rem', color: '#aaa' }}>{label}</span>
      <input type={type} value={form[key]} onChange={e => setForm(f => ({ ...f, [key]: e.target.value }))}
        required style={inputStyle} />
    </label>
  )

  return (
    <div style={{ minHeight: '100vh', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
      <form onSubmit={handleSubmit}
        style={{ background: '#1a1a1a', padding: '2rem', borderRadius: 8, width: 360, border: '1px solid #333' }}>
        <h1 style={{ marginBottom: '0.5rem' }}>{t('auth.register.title')}</h1>
        <p style={{ fontSize: '0.82rem', color: '#555', marginBottom: '1.5rem' }}>{t('auth.register.inviteActive')}</p>

        {error && <div style={{ color: '#f88', marginBottom: '1rem', fontSize: '0.9rem' }}>{error}</div>}

        {field('firstName', t('auth.register.firstName'))}
        {field('lastName', t('auth.register.lastName'))}
        {field('email', t('auth.register.email'), 'email')}
        {field('password', t('auth.register.password'), 'password')}

        <button type="submit" disabled={loading} style={btnStyle}>
          {loading ? t('auth.register.submitting') : t('auth.register.submit')}
        </button>

        <p style={{ textAlign: 'center', marginTop: '1rem', color: '#888', fontSize: '0.9rem' }}>
          {t('auth.register.alreadyRegistered')} <Link to="/login" style={{ color: '#88aaff' }}>{t('auth.register.login')}</Link>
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
