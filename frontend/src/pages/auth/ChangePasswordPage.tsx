import { useNavigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import ChangePasswordForm from '../../components/ChangePasswordForm'

export default function ChangePasswordPage() {
  const { t } = useTranslation()
  const navigate = useNavigate()

  function handleSuccess(token: string) {
    localStorage.setItem('auth_token', token)
    navigate('/')
    window.location.reload()
  }

  return (
    <div className="min-h-[80vh] flex items-center justify-center bg-bg">
      <div className="bg-surface p-8 rounded-lg w-[380px] border border-border"
        style={{ boxShadow: '0 2px 16px rgba(0,0,0,0.08)' }}>
        <h1 className="font-heading mb-2 text-[1.5rem] text-content">{t('auth.changePassword.title')}</h1>
        <p className="text-muted text-sm mb-6">
          {t('auth.changePassword.mustChangeHint')}
        </p>
        <ChangePasswordForm onSuccess={handleSuccess} submitLabel={t('auth.changePassword.setPassword')} />
      </div>
    </div>
  )
}
