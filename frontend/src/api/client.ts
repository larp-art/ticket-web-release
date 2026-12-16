import axios from 'axios'
import i18n from 'i18next'

export const apiClient = axios.create({
  baseURL: '/api',
  headers: { 'Content-Type': 'application/json' },
})

apiClient.interceptors.request.use((config) => {
  const token = localStorage.getItem('auth_token')
  if (token) config.headers.Authorization = `Bearer ${token}`
  // Sprache der Oberfläche: Der Server antwortet (Meldungen, E-Mails, Exporte) in derselben Sprache
  if (i18n.language) config.headers['X-Language'] = i18n.language
  return config
})

apiClient.interceptors.response.use(
  (res) => res,
  (err) => {
    const isLoginCall = err.config?.url?.includes('/auth/login')
    if (err.response?.status === 401 && !isLoginCall) {
      localStorage.removeItem('auth_token')
      window.location.href = '/login'
    }
    // Startpasswort noch nicht geändert — die API sperrt bis dahin alles (PasswordChangeEnforcementMiddleware).
    if (err.response?.status === 403 && err.response.data?.requiresPasswordChange
        && window.location.pathname !== '/change-password') {
      window.location.href = '/change-password'
    }
    // Zwei-Faktor-Anmeldung ist für die Rolle Pflicht, aber noch nicht eingerichtet (TwoFactorSetupEnforcementMiddleware).
    if (err.response?.status === 403 && err.response.data?.requiresTwoFactorSetup
        && window.location.pathname !== '/mein-konto/zwei-faktor') {
      window.location.href = '/mein-konto/zwei-faktor'
    }
    return Promise.reject(err)
  }
)
