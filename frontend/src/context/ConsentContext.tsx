import { createContext, useContext, useState } from 'react'

type ConsentState = 'accepted' | 'rejected' | null

interface ConsentContextType {
  consent: ConsentState
  accept: () => void
  reject: () => void
  // Einwilligung zurücksetzen (Rechtliches → "Cookie-Einstellungen ändern"): der Banner erscheint wieder
  reset: () => void
}

const ConsentContext = createContext<ConsentContextType | null>(null)

const STORAGE_KEY = 'cookie-consent'

export function ConsentProvider({ children }: { children: React.ReactNode }) {
  const [consent, setConsent] = useState<ConsentState>(() => {
    const stored = localStorage.getItem(STORAGE_KEY)
    return stored === 'accepted' || stored === 'rejected' ? stored : null
  })

  function accept() {
    localStorage.setItem(STORAGE_KEY, 'accepted')
    setConsent('accepted')
  }

  function reject() {
    localStorage.setItem(STORAGE_KEY, 'rejected')
    setConsent('rejected')
  }

  function reset() {
    localStorage.removeItem(STORAGE_KEY)
    setConsent(null)
  }

  return (
    <ConsentContext.Provider value={{ consent, accept, reject, reset }}>
      {children}
    </ConsentContext.Provider>
  )
}

export function useConsent() {
  const ctx = useContext(ConsentContext)
  if (!ctx) throw new Error('useConsent must be used inside ConsentProvider')
  return ctx
}
