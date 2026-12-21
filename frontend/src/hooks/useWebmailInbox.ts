import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'
import { usePlugins } from './usePlugins'
import type { ApiError } from '../types'

// Posteingang des Webmail-Addons (larp-art/addons/webmail) für Admin-Leiste und Orga-Dashboard: ungelesene Mails je
// Postfach, das die angemeldete Person sehen darf. Ob jemand den Webmailer benutzen darf, entscheidet allein das Addon
// (Admins + Rollen aus Admin → Addons → Webmailer) — 402/403 heißt hier einfach "kein Postfach", nicht "Fehler".
// Die Oberfläche selbst bettet MailboxPage (/admin/postfach) per iframe ein.

export const WEBMAIL_ADDON = 'Webmail'
export const WEBMAIL_APP_URL = '/api/webmail/app/'
export const MAILBOX_ROUTE = '/admin/postfach'

interface InboxSummary { accountId: string; unread: number; error: string | null }
interface MailAccount { id: string; displayName: string; emailAddress: string; shared: boolean }

export interface MailboxInfo {
  id: string
  name: string
  unread: number
  error: string | null
}

export interface WebmailInbox {
  /** Addon installiert und die Person hat Zugang (mindestens ein Abruf erfolgreich). */
  available: boolean
  loading: boolean
  unread: number
  mailboxes: MailboxInfo[]
}

const noAccess = (err: unknown) => {
  const status = (err as ApiError | null | undefined)?.response?.status
  return status === 401 || status === 402 || status === 403 || status === 404
}

export function useWebmailInbox(enabled = true): WebmailInbox {
  const plugins = usePlugins()
  const active = enabled && (plugins.data?.includes(WEBMAIL_ADDON) ?? false)

  const summary = useQuery({
    enabled: active,
    queryKey: ['webmail-summary'],
    queryFn: () => apiClient.get<InboxSummary[]>('/webmail/summary').then(r => r.data),
    // wie der Webmailer selbst (MailPoller): einmal pro Minute, nur solange der Tab sichtbar ist
    refetchInterval: 60_000,
    staleTime: 30_000,
    retry: (count, err) => !noAccess(err) && count < 2,
  })
  const accounts = useQuery({
    enabled: active && summary.isSuccess,
    queryKey: ['webmail-accounts'],
    queryFn: () => apiClient.get<MailAccount[]>('/webmail/accounts').then(r => r.data),
    staleTime: 5 * 60_000,
  })

  const mailboxes = (summary.data ?? []).map(s => {
    const account = accounts.data?.find(a => a.id === s.accountId)
    return { id: s.accountId, name: account?.displayName || account?.emailAddress || '…', unread: s.unread, error: s.error }
  })

  return {
    available: active && summary.isSuccess,
    loading: enabled && (plugins.isLoading || (active && summary.isLoading)),
    unread: mailboxes.reduce((sum, m) => sum + m.unread, 0),
    mailboxes,
  }
}
