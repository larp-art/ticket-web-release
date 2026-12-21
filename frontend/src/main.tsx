import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { AuthProvider } from './context/AuthContext'
import App from './App'
import { breakOutOfSelfFrame } from './utils/selfFrame'
import './design/defaultFonts'
import './index.css'
import './i18n/config'

const queryClient = new QueryClient()

// Backend-Seiten nur prüfen: Öffentliche Seiten dürfen auf derselben Domain eingebettet sein
const leavingFrame = window.location.pathname.startsWith('/admin') && breakOutOfSelfFrame()

if (!leavingFrame) {
  createRoot(document.getElementById('root')!).render(
    <StrictMode>
      <QueryClientProvider client={queryClient}>
        <AuthProvider>
          <App />
        </AuthProvider>
      </QueryClientProvider>
    </StrictMode>
  )
}
