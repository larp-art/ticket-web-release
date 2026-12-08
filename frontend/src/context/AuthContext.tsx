import { createContext, useContext, useState, useCallback } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { apiClient } from '../api/client'

// Einzige Quelle der Wahrheit dafür, welche Rollen Zugriff auf den Admin-Bereich (/admin) haben.
// Wird von App.tsx (Routewache), Footer.tsx (Menülink) und canAdmin unten gemeinsam verwendet,
// damit die drei nicht mehr unabhängig voneinander gepflegt werden und auseinanderdriften.
export const ADMIN_ROLES = ['Admin', 'Editor', 'Registrar', 'Observer', 'Kassenwart', 'EventManager', 'CheckIn', 'Ticketverwaltung']

// Accounts mit ausschließlich der Rolle "CheckIn" (keine der übrigen Admin-Rollen) gelten
// als "reine Check-In-Accounts" — für sie greifen die pro Event konfigurierbaren
// Zusatzrechte (Tickets anlegen/bearbeiten). Admin/Registrar/etc. sind davon nie betroffen.
const FULL_ADMIN_ROLES = ADMIN_ROLES.filter(r => r !== 'CheckIn')
export const isCheckInOnlyRole = (roles: string[]) =>
  roles.includes('CheckIn') && !roles.some(r => FULL_ADMIN_ROLES.includes(r))

interface AuthUser {
  id: string
  email: string
  firstName: string
  lastName: string
  roles: string[]
}

/** Ergebnis eines vollständigen Logins (Token gesetzt). */
export interface LoginDone {
  kind: 'done'
  requiresPasswordChange: boolean
  requiresTwoFactorSetup: boolean
  recoveryCodesLeft?: number | null
}

/** Passwort stimmt, aber die Zwei-Faktor-Anmeldung verlangt noch einen Code (siehe completeTwoFactor). */
export interface LoginTwoFactor {
  kind: 'twoFactor'
  challenge: string
  method: 'app' | 'email'
  email: string | null
  /** Die Mail mit dem Code ging nicht raus. */
  codeMailFailed: boolean
}

interface TokenResponse {
  token: string
  requiresPasswordChange?: boolean
  requiresTwoFactorSetup?: boolean
  deviceToken?: string | null
  recoveryCodesLeft?: number | null
}

// Gemerkte Geräte ("30 Tage merken"): je Adresse ein Token, das der Server beim Login statt des Codes akzeptiert.
// Mehrere Konten im selben Browser bekommen je ein eigenes.
const TRUSTED_KEY = 'trusted_devices'
function loadTrusted(): Record<string, string> {
  try { return JSON.parse(localStorage.getItem(TRUSTED_KEY) ?? '{}') ?? {} } catch { return {} }
}
function saveTrusted(email: string, token: string | null) {
  try {
    const all = loadTrusted()
    if (token) all[email.trim().toLowerCase()] = token
    else delete all[email.trim().toLowerCase()]
    localStorage.setItem(TRUSTED_KEY, JSON.stringify(all))
  } catch { /* Speicher nicht verfügbar: dann eben jedes Mal mit Code */ }
}

interface AuthContextValue {
  token: string | null
  user: AuthUser | null
  login: (email: string, password: string) => Promise<LoginDone | LoginTwoFactor>
  completeTwoFactor: (email: string, challenge: string, code: string, rememberDevice: boolean) => Promise<LoginDone>
  /** Neues Token nach einer Änderung am eigenen Konto übernehmen (Zwei-Faktor-Einstellungen rotieren den SecurityStamp). */
  applyToken: (token: string) => void
  logout: () => void
  isAdmin: boolean
  canAdmin: boolean  // any admin role
}

function parseJwt(token: string): AuthUser | null {
  try {
    const payload = JSON.parse(atob(token.split('.')[1]))
    return {
      id: payload['http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier'],
      email: payload['http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress'],
      firstName: payload['http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name']?.split(' ')[0] ?? '',
      lastName: payload['http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name']?.split(' ').slice(1).join(' ') ?? '',
      roles: [payload['http://schemas.microsoft.com/ws/2008/06/identity/claims/role'] ?? []].flat(),
    }
  } catch {
    return null
  }
}

const AuthContext = createContext<AuthContextValue | null>(null)

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const queryClient = useQueryClient()
  // Initialer Zustand aus localStorage lesen (beim ersten Laden der Seite)
  const [token, setToken] = useState<string | null>(() => localStorage.getItem('auth_token'))
  const [user, setUser] = useState<AuthUser | null>(() => {
    const t = localStorage.getItem('auth_token')
    return t ? parseJwt(t) : null
  })

  const finish = useCallback((data: TokenResponse): LoginDone => {
    const newToken = data.token
    localStorage.setItem('auth_token', newToken)
    // Abfrage-Cache des vorherigen Nutzers verwerfen — sonst sieht der neu angemeldete Nutzer
    // (gleicher Browser, ohne Seiten-Reload) noch z.B. die Benutzerliste eines Admins.
    queryClient.clear()
    setToken(newToken)
    setUser(parseJwt(newToken))
    return {
      kind: 'done',
      requiresPasswordChange: data.requiresPasswordChange ?? false,
      requiresTwoFactorSetup: data.requiresTwoFactorSetup ?? false,
      recoveryCodesLeft: data.recoveryCodesLeft,
    }
  }, [queryClient])

  const login = useCallback(async (email: string, password: string): Promise<LoginDone | LoginTwoFactor> => {
    const deviceToken = loadTrusted()[email.trim().toLowerCase()]
    const res = await apiClient.post<TokenResponse & { twoFactorRequired?: boolean; challenge?: string; method?: 'app' | 'email'; email?: string | null; codeMailFailed?: boolean }>(
      '/auth/login', { email, password, deviceToken })
    if (res.data.twoFactorRequired) {
      // Gemerktes Gerät abgelaufen oder vergessen: Token verwerfen, beim nächsten Mal neu merken.
      if (deviceToken) saveTrusted(email, null)
      return { kind: 'twoFactor', challenge: res.data.challenge!, method: res.data.method!, email: res.data.email ?? null, codeMailFailed: res.data.codeMailFailed ?? false }
    }
    return finish(res.data)
  }, [finish])

  const completeTwoFactor = useCallback(async (email: string, challenge: string, code: string, rememberDevice: boolean) => {
    const res = await apiClient.post<TokenResponse>('/auth/login/two-factor', { challenge, code, rememberDevice })
    if (res.data.deviceToken) saveTrusted(email, res.data.deviceToken)
    return finish(res.data)
  }, [finish])

  const applyToken = useCallback((newToken: string) => {
    localStorage.setItem('auth_token', newToken)
    setToken(newToken)
    setUser(parseJwt(newToken))
  }, [])

  const logout = useCallback(() => {
    localStorage.removeItem('auth_token')
    queryClient.clear()
    setToken(null)
    setUser(null)
  }, [queryClient])

  const roles = user?.roles ?? []

  return (
    <AuthContext.Provider value={{
      token,
      user,
      login,
      completeTwoFactor,
      applyToken,
      logout,
      isAdmin: roles.includes('Admin'),
      canAdmin: roles.some(r => ADMIN_ROLES.includes(r)),
    }}>
      {children}
    </AuthContext.Provider>
  )
}

export function useAuth() {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth muss innerhalb von AuthProvider verwendet werden')
  return ctx
}
