import { useEffect } from 'react'
import { BrowserRouter, Routes, Route, Navigate, Outlet, useLocation } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useAuth, ADMIN_ROLES } from './context/AuthContext'
import { useEventAccess } from './hooks/useEventAccess'
import { breakOutOfSelfFrame } from './utils/selfFrame'
import Navbar from './components/Navbar'
import Footer from './components/Footer'
import AdminNavbar from './components/AdminNavbar'
import HomePage from './pages/public/HomePage'
import EventPage from './pages/public/EventPage'
import EventsListPage from './pages/public/EventsListPage'
import LoginPage from './pages/auth/LoginPage'
import RegisterPage from './pages/auth/RegisterPage'
import ForgotPasswordPage from './pages/auth/ForgotPasswordPage'
import ResetPasswordPage from './pages/auth/ResetPasswordPage'
import ConfirmEmailChangePage from './pages/auth/ConfirmEmailChangePage'
import ChangePasswordPage from './pages/auth/ChangePasswordPage'
import MeinKontoPage from './pages/public/MeinKontoPage'
import TwoFactorPage from './pages/public/TwoFactorPage'
import DashboardPage from './pages/admin/DashboardPage'
import EventsAdminPage from './pages/admin/EventsAdminPage'
import UsersAdminPage from './pages/admin/UsersAdminPage'
import LocationsAdminPage from './pages/admin/LocationsAdminPage'
import LocationReportsPage from './pages/admin/LocationReportsPage'
import EventDetailAdminPage from './pages/admin/EventDetailAdminPage'
import ContentPage from './pages/public/ContentPage'
import LegalRedirect from './pages/public/LegalRedirect'
import LegalPage from './pages/public/LegalPage'
import RegistrationPage from './pages/public/RegistrationPage'
import PagesAdminPage from './pages/admin/PagesAdminPage'
import SettingsAdminPage from './pages/admin/SettingsAdminPage'
import SettingsWebsitePage from './pages/admin/SettingsWebsitePage'
import SettingsAdminAreaPage from './pages/admin/SettingsAdminAreaPage'
import SettingsEventsPage from './pages/admin/SettingsEventsPage'
import SettingsTicketsPage from './pages/admin/SettingsTicketsPage'
import BlacklistAdminPage from './pages/admin/BlacklistAdminPage'
import SettingsLegalPage from './pages/admin/SettingsLegalPage'
import SettingsUsersPage from './pages/admin/SettingsUsersPage'
import SettingsLocationPage from './pages/admin/SettingsLocationPage'
import SettingsLicensePage from './pages/admin/SettingsLicensePage'
import SettingsTelemetryPage from './pages/admin/SettingsTelemetryPage'
import SettingsLanguagesPage from './pages/admin/SettingsLanguagesPage'
import FeatureFlagsAdminPage from './pages/admin/FeatureFlagsAdminPage'
import AddonWidgetPage from './pages/admin/AddonWidgetPage'
import AddonEmbedPage from './pages/admin/AddonEmbedPage'
import MediathekPage from './pages/admin/MediathekPage'
import DownloadsAdminPage from './pages/admin/DownloadsAdminPage'
import MailboxPage, { RequireMailbox } from './pages/admin/MailboxPage'
import DownloadsPage from './pages/public/DownloadsPage'
import RequireOrga from './pages/orga/RequireOrga'
import RequireInfomails from './pages/admin/RequireInfomails'
import RequireDashboard from './pages/admin/RequireDashboard'
import OrgaDashboardPage from './pages/orga/OrgaDashboardPage'
import OrgaAreaPage from './pages/orga/OrgaAreaPage'
import OrgaTextPage from './pages/orga/OrgaTextPage'
import OrgaDiagramPage from './pages/orga/OrgaDiagramPage'
import MeineBuchungPage from './pages/public/MeineBuchungPage'
import MeineDatenPage from './pages/public/MeineDatenPage'
import BewerbungPage from './pages/public/BewerbungPage'
import CharakterAnpassenPage from './pages/public/CharakterAnpassenPage'
import TicketsAdminPage from './pages/admin/TicketsAdminPage'
import EventTicketsAdminPage from './pages/admin/EventTicketsAdminPage'
import CheckInAdminPage from './pages/admin/CheckInAdminPage'
import EventCheckInAdminPage from './pages/admin/EventCheckInAdminPage'
import CharacterApplicationDetailPage from './pages/admin/CharacterApplicationDetailPage'
import PlayerDistributionPage from './pages/admin/PlayerDistributionPage'
import SitePlanEditorPage from './pages/admin/SitePlanEditorPage'
import PlayerDistributionIndexPage from './pages/admin/PlayerDistributionIndexPage'
import InfomailsPage from './pages/admin/InfomailsPage'
import InfomailDesignerPage from './pages/admin/InfomailDesignerPage'
import RolesAdminPage from './pages/admin/RolesAdminPage'
import AddonParticipantsPage from './pages/admin/AddonParticipantsPage'
import DruckereiPage from './pages/admin/DruckereiPage'
import DruckvorlagenIndexPage from './pages/admin/DruckvorlagenIndexPage'
import GalleriesPage from './pages/public/GalleriesPage'
import GalleryDetailPage from './pages/public/GalleryDetailPage'
import GalleriesAdminPage from './pages/admin/GalleriesAdminPage'
import EmbedLayout from './components/EmbedLayout'
import CookieBanner from './components/CookieBanner'
import GoogleAnalytics from './components/GoogleAnalytics'
import DynamicFavicon from './components/DynamicFavicon'
import { DesignSettingsProvider } from './design/DesignSettingsProvider'
import DesignAdminPage from './pages/admin/DesignAdminPage'
import ColorSchemesAdminPage from './pages/admin/ColorSchemesAdminPage'
import { ConsentProvider } from './context/ConsentContext'
import AutoLogoffGuard from './components/admin/AutoLogoffGuard'
import { ThemeProvider, useTheme } from './context/ThemeContext'
import { useMaintenanceMode } from './hooks/useMaintenanceMode'
import MaintenancePage from './components/MaintenancePage'
import MaintenanceBanner from './components/MaintenanceBanner'
import LicenseBanner from './components/LicenseBanner'

export function RequireAuth({ children }: { children: React.ReactNode }) {
  const { token } = useAuth()
  if (!token) return <Navigate to="/login" replace />
  return <>{children}</>
}

export function RequireRole({ roles, children }: { roles: string[], children: React.ReactNode }) {
  const { token, user } = useAuth()
  if (!token) return <Navigate to="/login" replace />
  if (!roles.some(r => user?.roles.includes(r))) return <Navigate to="/" replace />
  return <>{children}</>
}

// Alte Adressen des Orga-Bereichs (/orga, /orga/areas/…) auf den Admin-Bereich umleiten
function RedirectOldOrga() {
  const location = useLocation()
  return <Navigate to={'/admin' + location.pathname + location.search} replace />
}

function RequireAdmin({ children }: { children: React.ReactNode }) {
  return <RequireRole roles={ADMIN_ROLES}>{children}</RequireRole>
}

// Seiten rund um Veranstaltungen: dazu alle mit einer Freigabe oder dem Recht "Veranstaltungen anlegen", auch ohne Admin-Rolle.
// Welche Veranstaltungen und was darin geht, prüft der Server.
function RequireEventArea({ children }: { children: React.ReactNode }) {
  const { t } = useTranslation()
  const { token, canAdmin } = useAuth()
  const { hasEventArea, isLoading } = useEventAccess()
  if (!token) return <Navigate to="/login" replace />
  if (!canAdmin && isLoading) return <div className="p-8 text-[color:var(--acf-888888,#888888)]">{t('admin.common.loading')}</div>
  if (!canAdmin && !hasEventArea) return <Navigate to="/" replace />
  return <>{children}</>
}

function PublicLayout() {
  const mode = useMaintenanceMode()
  const location = useLocation()
  // /login bleibt bei "on" bewusst erreichbar, damit sich Admins einloggen und den Modus
  // wieder zurücksetzen können — der komplette /admin-Bereich liegt ohnehin in einer eigenen,
  // von diesem Layout unabhängigen Route-Gruppe.
  const showMaintenancePage = mode === 'on' && location.pathname !== '/login'

  // React Router ändert beim Navigieren nicht die Scroll-Position (anders als ein "echter"
  // Seitenwechsel). Ohne Reset landet man auf der neuen Seite genau so weit gescrollt wie auf
  // der vorherigen — bei Bühnen-Seiten sieht das dann so aus, als würde die (sticky) Navbar
  // das Bühnenbild oben überlappen, obwohl beide im Layout sauber aneinander andocken.
  useEffect(() => { window.scrollTo(0, 0) }, [location.pathname])

  return (
    <div style={{ display: 'flex', flexDirection: 'column', minHeight: '100vh' }}>
      <Navbar />
      <LicenseBanner />
      {mode === 'medium' && <MaintenanceBanner />}
      <div style={{ flex: 1 }}>
        {showMaintenancePage ? <MaintenancePage /> : <Outlet />}
      </div>
      <Footer />
    </div>
  )
}

// Für Wechsel innerhalb der Oberfläche; beim Laden prüft schon main.tsx, bevor etwas gezeichnet wird.
function useBreakOutOfSelfFrame() {
  useEffect(() => { breakOutOfSelfFrame() }, [])
}

function AdminLayoutWrapper() {
  const { theme } = useTheme()
  useBreakOutOfSelfFrame()
  // Dialoge, die per Portal direkt in <body> hängen, brauchen das Theme ebenfalls (helle Gegenstücke der festen
  // Admin-Farben, siehe admin-colors.css)
  useEffect(() => {
    // <html> für den Scrollbalken des Fensters (index.css)
    const targets = [document.documentElement, document.body]
    targets.forEach(el => { el.dataset.adminTheme = theme })
    return () => targets.forEach(el => { delete el.dataset.adminTheme })
  }, [theme])
  return (
    <div className="admin-layout" data-admin-theme={theme} style={{ display: 'flex', flexDirection: 'column', height: '100dvh' }}>
      <AutoLogoffGuard />
      <AdminNavbar />
      <div style={{ flex: 1, overflowY: 'auto', display: 'flex', flexDirection: 'column' }}>
        <Outlet />
      </div>
    </div>
  )
}

export default function App() {
  return (
    <ConsentProvider>
      <GoogleAnalytics />
      <DynamicFavicon />
      <DesignSettingsProvider />
      <BrowserRouter>
        <CookieBanner />
        <Routes>

        {/* Öffentliche Seiten mit Navbar */}
        <Route element={<PublicLayout />}>
          <Route path="/" element={<HomePage />} />
          <Route path="/events" element={<EventsListPage />} />
          <Route path="/downloads" element={<DownloadsPage />} />
          <Route path="/events/:slug" element={<EventPage />} />
          <Route path="/events/:slug/register" element={<RegistrationPage />} />
          <Route path="/events/:slug/uebernahme" element={<RegistrationPage transfer />} />
          <Route path="/login" element={<LoginPage />} />
          <Route path="/register" element={<RegisterPage />} />
          <Route path="/forgot-password" element={<ForgotPasswordPage />} />
          <Route path="/reset-password" element={<ResetPasswordPage />} />
          <Route path="/confirm-email-change" element={<ConfirmEmailChangePage />} />
          <Route path="/change-password" element={<RequireAuth><ChangePasswordPage /></RequireAuth>} />
          <Route path="/mein-konto" element={<RequireAuth><MeinKontoPage /></RequireAuth>} />
          <Route path="/mein-konto/zwei-faktor" element={<RequireAuth><TwoFactorPage /></RequireAuth>} />

<Route path="/meine-buchung" element={<MeineBuchungPage />} />
          <Route path="/meine-daten" element={<MeineDatenPage />} />
          <Route path="/bewerbung" element={<BewerbungPage />} />
          <Route path="/charakter-anpassen" element={<CharakterAnpassenPage />} />
          <Route path="/galerien" element={<GalleriesPage />} />
          <Route path="/galerien/:slug" element={<GalleryDetailPage />} />
          {/* Feste Adressen der Rechtsseiten (Einstellungen → Rechtliches), vor der allgemeinen Inhaltsseite */}
          <Route path="/impressum" element={<LegalRedirect kind="imprint" />} />
          <Route path="/datenschutz" element={<LegalRedirect kind="privacy" />} />
          <Route path="/rechtliches" element={<LegalPage />} />
          <Route path="/:slug" element={<ContentPage />} />
        </Route>

        {/* Einbettbare Seiten ohne Navbar/Footer, für <iframe> auf fremden Seiten (siehe
            EMBED_FRAME_ANCESTORS/nginx.conf.template) — teilt sich die Seiten-Komponenten
            1:1 mit den normalen Routen oben, nur ohne das umgebende Layout. */}
        <Route element={<EmbedLayout />}>
          <Route path="/embed/events" element={<EventsListPage />} />
          <Route path="/embed/events/:slug" element={<EventPage />} />
          <Route path="/embed/events/:slug/register" element={<RegistrationPage />} />
          <Route path="/embed/events/:slug/uebernahme" element={<RegistrationPage transfer />} />
        </Route>

        {/* Admin-Bereich — Theme-fähiges Layout */}
        {/* Orga-Bereich: Menüpunkt im Admin-Bereich (gleiche Leiste), Zugang aber über das Modul-Recht "Orga-Bereich" statt
            über die Admin-Rollen — siehe RequireOrga. */}
        <Route element={<RequireOrga><ThemeProvider><AdminLayoutWrapper /></ThemeProvider></RequireOrga>}>
          <Route path="/admin/orga" element={<OrgaDashboardPage />} />
          <Route path="/admin/orga/areas/:id" element={<OrgaAreaPage />} />
          <Route path="/admin/orga/items/:id" element={<OrgaTextPage />} />
          <Route path="/admin/orga/diagrams/:id" element={<OrgaDiagramPage />} />
        </Route>
        {/* Postfach (Webmail-Addon) als Unterseite des Backends — Zugang entscheidet das Addon (Admins + freigegebene Rollen),
            daher eigener Guard statt RequireAdmin: so kommt z.B. auch ein Orga-Team mit Postfach-Freigabe hinein. */}
        <Route element={<RequireMailbox><ThemeProvider><AdminLayoutWrapper /></ThemeProvider></RequireMailbox>}>
          <Route path="/admin/postfach" element={<MailboxPage />} />
        </Route>
        {/* Dashboard: Zugang über das Recht "Dashboard sehen" (Admin immer) — auch für eigene Rollen, siehe RequireDashboard */}
        <Route element={<RequireDashboard><ThemeProvider><AdminLayoutWrapper /></ThemeProvider></RequireDashboard>}>
          <Route path="/admin" element={<DashboardPage />} />
        </Route>
        {/* Infomails: Recht "Infomails" der Rollen-Matrix (Admin immer), mit einer Freigabe nur die Versandseite — siehe RequireInfomails */}
        <Route element={<RequireInfomails><ThemeProvider><AdminLayoutWrapper /></ThemeProvider></RequireInfomails>}>
          <Route path="/admin/infomails" element={<InfomailsPage />} />
          <Route path="/admin/infomails/elements" element={<Navigate to="/admin/infomails" replace />} />
          <Route path="/admin/infomails/new" element={<Navigate to="/admin/infomails" replace />} />
          <Route path="/admin/infomails/:id/edit" element={<RequireInfomails edit><InfomailDesignerPage /></RequireInfomails>} />
        </Route>
        {/* Frühere Adressen /orga… (Lesezeichen) */}
        <Route path="/orga/*" element={<RedirectOldOrga />} />

        {/* Addon-Oberfläche unter dem Backend-Menü (Einstellungen → Addons, Darstellung "unter dem Backend-Menü"). Nur angemeldet; welche
            Einträge es gibt, filtert /api/plugins/dock nach Rolle, die Rechte prüft die Oberfläche des Addons selbst. */}
        <Route element={<RequireAuth><ThemeProvider><AdminLayoutWrapper /></ThemeProvider></RequireAuth>}>
          <Route path="/admin/addons/open/:addon/:id" element={<AddonEmbedPage />} />
        </Route>

        <Route element={<RequireEventArea><ThemeProvider><AdminLayoutWrapper /></ThemeProvider></RequireEventArea>}>
          <Route path="/admin/events" element={<EventsAdminPage />} />
          <Route path="/admin/events/:id" element={<EventDetailAdminPage />} />
          <Route path="/admin/tickets" element={<TicketsAdminPage />} />
          <Route path="/admin/tickets/:slug" element={<EventTicketsAdminPage />} />
          <Route path="/admin/tickets/:slug/addons" element={<AddonParticipantsPage />} />
          <Route path="/admin/checkin" element={<CheckInAdminPage />} />
          <Route path="/admin/checkin/:slug" element={<EventCheckInAdminPage />} />
          <Route path="/admin/druckvorlagen" element={<DruckvorlagenIndexPage />} />
          <Route path="/admin/druckvorlagen/:slug" element={<DruckereiPage />} />
          <Route path="/admin/character-applications/:id" element={<CharacterApplicationDetailPage />} />
          <Route path="/admin/distribution" element={<PlayerDistributionIndexPage />} />
          <Route path="/admin/distribution/:slug" element={<PlayerDistributionPage />} />
          <Route path="/admin/distribution/:slug/plan/:positionId" element={<SitePlanEditorPage />} />
        </Route>

        <Route element={<RequireAdmin><ThemeProvider><AdminLayoutWrapper /></ThemeProvider></RequireAdmin>}>
          <Route path="/admin/users" element={<UsersAdminPage />} />
          <Route path="/admin/locations" element={<LocationsAdminPage />} />
          <Route path="/admin/location-reports" element={<LocationReportsPage />} />
          <Route path="/admin/pages" element={<PagesAdminPage />} />
          <Route path="/admin/settings" element={<SettingsAdminPage />} />
          <Route path="/admin/settings/design" element={<DesignAdminPage />} />
          <Route path="/admin/settings/color-schemes" element={<ColorSchemesAdminPage />} />
          <Route path="/admin/settings/website" element={<SettingsWebsitePage />} />
          <Route path="/admin/settings/admin" element={<SettingsAdminAreaPage />} />
          <Route path="/admin/settings/events" element={<SettingsEventsPage />} />
          <Route path="/admin/settings/tickets" element={<SettingsTicketsPage />} />
          <Route path="/admin/settings/tickets/blacklist" element={<BlacklistAdminPage />} />
          <Route path="/admin/settings/legal" element={<SettingsLegalPage />} />
          <Route path="/admin/settings/users" element={<SettingsUsersPage />} />
          <Route path="/admin/settings/location" element={<SettingsLocationPage />} />
          <Route path="/admin/settings/license" element={<SettingsLicensePage />} />
          <Route path="/admin/settings/telemetry" element={<SettingsTelemetryPage />} />
          <Route path="/admin/settings/languages" element={<SettingsLanguagesPage />} />
          <Route path="/admin/addons" element={<FeatureFlagsAdminPage />} />
          <Route path="/admin/addons/plugins/:key" element={<AddonWidgetPage />} />
          <Route path="/admin/mediathek" element={<MediathekPage />} />
          <Route path="/admin/downloads" element={<DownloadsAdminPage />} />
          <Route path="/admin/roles" element={<RolesAdminPage />} />
          <Route path="/admin/galleries" element={<GalleriesAdminPage />} />
        </Route>
        </Routes>
      </BrowserRouter>
    </ConsentProvider>
  )
}
