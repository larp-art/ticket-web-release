import { apiClient } from '../api/client'

export interface AuthState {
  token: string | null
  user: { id: string; email: string; firstName: string; lastName: string; roles: string[] } | null
}

function parseJwt(token: string) {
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

export function getAuthState(): AuthState {
  const token = localStorage.getItem('auth_token')
  if (!token) return { token: null, user: null }
  return { token, user: parseJwt(token) }
}

export async function login(email: string, password: string) {
  const res = await apiClient.post<{ token: string }>('/auth/login', { email, password })
  localStorage.setItem('auth_token', res.data.token)
  return parseJwt(res.data.token)
}

export async function register(email: string, password: string, firstName: string, lastName: string, inviteToken: string) {
  await apiClient.post('/auth/register', { email, password, firstName, lastName, inviteToken })
}

export function logout() {
  localStorage.removeItem('auth_token')
  window.location.href = '/login'
}

export function isAdmin(state: AuthState): boolean {
  return state.user?.roles.includes('Admin') ?? false
}
