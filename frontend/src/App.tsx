import { useEffect, type ReactNode } from 'react'
import { BrowserRouter, Routes, Route, Navigate, Outlet, useLocation } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useAuth, ADMIN_ROLES } from './context/AuthContext'
import { useEventAccess } from './hooks/useEventAccess'
import Navbar from './components/Navbar'
import Footer from './components/Footer'
import InfoBannerArea from './components/InfoBanners'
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
import ContentPage from './pages/public/ContentPage'
import LegalRedirect from './pages/public/LegalRedirect'
import EventIdRedirect from './pages/public/EventIdRedirect'
import LegalPage from './pages/public/LegalPage'
import RegistrationPage from './pages/public/RegistrationPage'
import RequireMailbox from './pages/admin/RequireMailbox'
import DownloadsPage from './pages/public/DownloadsPage'
import RequireOrga from './pages/orga/RequireOrga'
import RequireInfomails from './pages/admin/RequireInfomails'
import RequireDashboard from './pages/admin/RequireDashboard'
import MeineBuchungPage from './pages/public/MeineBuchungPage'
import MeineDatenPage from './pages/public/MeineDatenPage'
import CharakterAnpassenPage from './pages/public/CharakterAnpassenPage'
import GalleriesPage from './pages/public/GalleriesPage'
import GalleryDetailPage from './pages/public/GalleryDetailPage'
import EmbedLayout from './components/EmbedLayout'
import CookieBanner from './components/CookieBanner'
import GoogleAnalytics from './components/GoogleAnalytics'
import DynamicFavicon from './components/DynamicFavicon'
import { DesignSettingsProvider } from './design/DesignSettingsProvider'
import { ConsentProvider } from './context/ConsentContext'
import { useMaintenanceMode } from './hooks/useMaintenanceMode'
import MaintenancePage from './components/MaintenancePage'
import MaintenanceBanner from './components/MaintenanceBanner'
import LicenseBanner from './components/LicenseBanner'
import { DialogProvider } from './components/ui/DialogProvider'
import LazyBoundary from './components/ui/LazyBoundary'
import { lazyPage } from './utils/lazyPage'

// Backend-Code (Admin-Layout und alle Admin-/Orga-Seiten) wird erst nachgeladen, wenn eine Route im Backend aufgerufen
// wird und die Wache davor (Anmeldung, Rolle bzw. die vom Server gemeldeten Rechte) durchgelassen hat. Öffentliche Seiten
// und die Anmeldung bleiben im ersten Paket, damit Login und Wartungsseite immer funktionieren.
// Bewerbung bringt den Texteditor mit (groß, selten gebraucht)
const BewerbungPage = lazyPage(() => import('./pages/public/BewerbungPage'))
const AdminLayout = lazyPage(() => import('./components/admin/AdminLayout'))
const DashboardPage = lazyPage(() => import('./pages/admin/DashboardPage'))
const EventsAdminPage = lazyPage(() => import('./pages/admin/EventsAdminPage'))
const UsersAdminPage = lazyPage(() => import('./pages/admin/UsersAdminPage'))
const LocationsAdminPage = lazyPage(() => import('./pages/admin/LocationsAdminPage'))
const LocationReportsPage = lazyPage(() => import('./pages/admin/LocationReportsPage'))
const EventDetailAdminPage = lazyPage(() => import('./pages/admin/EventDetailAdminPage'))
const PagesAdminPage = lazyPage(() => import('./pages/admin/PagesAdminPage'))
const SettingsAdminPage = lazyPage(() => import('./pages/admin/SettingsAdminPage'))
const SettingsWebsitePage = lazyPage(() => import('./pages/admin/SettingsWebsitePage'))
const SettingsInfoBannersPage = lazyPage(() => import('./pages/admin/SettingsInfoBannersPage'))
const SettingsStripePage = lazyPage(() => import('./pages/admin/SettingsStripePage'))
const SettingsStoragePage = lazyPage(() => import('./pages/admin/SettingsStoragePage'))
const SettingsAdminAreaPage = lazyPage(() => import('./pages/admin/SettingsAdminAreaPage'))
const SettingsEventsPage = lazyPage(() => import('./pages/admin/SettingsEventsPage'))
const SettingsTicketsPage = lazyPage(() => import('./pages/admin/SettingsTicketsPage'))
const BlacklistAdminPage = lazyPage(() => import('./pages/admin/BlacklistAdminPage'))
const SettingsLegalPage = lazyPage(() => import('./pages/admin/SettingsLegalPage'))
const SettingsUsersPage = lazyPage(() => import('./pages/admin/SettingsUsersPage'))
const SettingsLocationPage = lazyPage(() => import('./pages/admin/SettingsLocationPage'))
const SettingsLicensePage = lazyPage(() => import('./pages/admin/SettingsLicensePage'))
const SettingsTelemetryPage = lazyPage(() => import('./pages/admin/SettingsTelemetryPage'))
const SettingsLanguagesPage = lazyPage(() => import('./pages/admin/SettingsLanguagesPage'))
const FeatureFlagsAdminPage = lazyPage(() => import('./pages/admin/FeatureFlagsAdminPage'))
const AddonWidgetPage = lazyPage(() => import('./pages/admin/AddonWidgetPage'))
const AddonEmbedPage = lazyPage(() => import('./pages/admin/AddonEmbedPage'))
const MediathekPage = lazyPage(() => import('./pages/admin/MediathekPage'))
const DownloadsAdminPage = lazyPage(() => import('./pages/admin/DownloadsAdminPage'))
const MailboxPage = lazyPage(() => import('./pages/admin/MailboxPage'))
const OrgaDashboardPage = lazyPage(() => import('./pages/orga/OrgaDashboardPage'))
const OrgaAreaPage = lazyPage(() => import('./pages/orga/OrgaAreaPage'))
const OrgaTextPage = lazyPage(() => import('./pages/orga/OrgaTextPage'))
const OrgaDiagramPage = lazyPage(() => import('./pages/orga/OrgaDiagramPage'))
const TicketsAdminPage = lazyPage(() => import('./pages/admin/TicketsAdminPage'))
const EventTicketsAdminPage = lazyPage(() => import('./pages/admin/eventTickets/EventTicketsAdminPage'))
const CheckInAdminPage = lazyPage(() => import('./pages/admin/CheckInAdminPage'))
const EventCheckInAdminPage = lazyPage(() => import('./pages/admin/EventCheckInAdminPage'))
const CharacterApplicationDetailPage = lazyPage(() => import('./pages/admin/CharacterApplicationDetailPage'))
const PlayerDistributionPage = lazyPage(() => import('./pages/admin/playerDistribution/PlayerDistributionPage'))
const SitePlanEditorPage = lazyPage(() => import('./pages/admin/SitePlanEditorPage'))
const PlayerDistributionIndexPage = lazyPage(() => import('./pages/admin/PlayerDistributionIndexPage'))
const InfomailsPage = lazyPage(() => import('./pages/admin/InfomailsPage'))
const InfomailDesignerPage = lazyPage(() => import('./pages/admin/InfomailDesignerPage'))
const RolesAdminPage = lazyPage(() => import('./pages/admin/RolesAdminPage'))
const AddonParticipantsPage = lazyPage(() => import('./pages/admin/AddonParticipantsPage'))
const DruckereiPage = lazyPage(() => import('./pages/admin/DruckereiPage'))
const DruckvorlagenIndexPage = lazyPage(() => import('./pages/admin/DruckvorlagenIndexPage'))
const GalleriesAdminPage = lazyPage(() => import('./pages/admin/GalleriesAdminPage'))
const DesignAdminPage = lazyPage(() => import('./pages/admin/DesignAdminPage'))
const ColorSchemesAdminPage = lazyPage(() => import('./pages/admin/ColorSchemesAdminPage'))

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
  if (!canAdmin && isLoading) return <div className="p-8 text-fg-muted">{t('admin.common.loading')}</div>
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
    <div className="flex flex-col min-h-screen">
      <Navbar />
      <LicenseBanner />
      {mode === 'medium' && <MaintenanceBanner />}
      <InfoBannerArea position="belowHeader" />
      <div className="flex-1">
        {showMaintenancePage ? <MaintenancePage /> : <LazyArea><Outlet /></LazyArea>}
      </div>
      <InfoBannerArea position="aboveFooter" />
      <Footer />
      <InfoBannerArea position="belowFooter" />
    </div>
  )
}

/** Platzhalter, solange ein nachgeladener Bereich kommt */
/** Hülle um nachgeladene Bereiche: „Lädt …“ und, wenn die Datei nicht geholt werden kann, ein Hinweis statt einer leeren Seite. */
function LazyArea({ children }: { children: ReactNode }) {
  const { pathname } = useLocation()
  return <LazyBoundary resetKey={pathname} fallback={<PageLoading />}>{children}</LazyBoundary>
}

export function PageLoading() {
  const { t } = useTranslation()
  return <div className="p-8 text-fg-muted">{t('admin.common.loading')}</div>
}

export default function App() {
  return (
    <ConsentProvider>
      <DialogProvider>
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
          <Route path="/e/:id" element={<EventIdRedirect />} />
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
        <Route element={<RequireOrga><LazyArea><AdminLayout /></LazyArea></RequireOrga>}>
          <Route path="/admin/orga" element={<OrgaDashboardPage />} />
          <Route path="/admin/orga/areas/:id" element={<OrgaAreaPage />} />
          <Route path="/admin/orga/items/:id" element={<OrgaTextPage />} />
          <Route path="/admin/orga/diagrams/:id" element={<OrgaDiagramPage />} />
        </Route>
        {/* Postfach (Webmail-Addon) als Unterseite des Backends — Zugang entscheidet das Addon (Admins + freigegebene Rollen),
            daher eigener Guard statt RequireAdmin: so kommt z.B. auch ein Orga-Team mit Postfach-Freigabe hinein. */}
        <Route element={<RequireMailbox><LazyArea><AdminLayout /></LazyArea></RequireMailbox>}>
          <Route path="/admin/postfach" element={<MailboxPage />} />
        </Route>
        {/* Dashboard: Zugang über das Recht "Dashboard sehen" (Admin immer) — auch für eigene Rollen, siehe RequireDashboard */}
        <Route element={<RequireDashboard><LazyArea><AdminLayout /></LazyArea></RequireDashboard>}>
          <Route path="/admin" element={<DashboardPage />} />
        </Route>
        {/* Infomails: Recht "Infomails" der Rollen-Matrix (Admin immer), mit einer Freigabe nur die Versandseite — siehe RequireInfomails */}
        <Route element={<RequireInfomails><LazyArea><AdminLayout /></LazyArea></RequireInfomails>}>
          <Route path="/admin/infomails" element={<InfomailsPage />} />
          <Route path="/admin/infomails/elements" element={<Navigate to="/admin/infomails" replace />} />
          <Route path="/admin/infomails/new" element={<Navigate to="/admin/infomails" replace />} />
          <Route path="/admin/infomails/:id/edit" element={<RequireInfomails edit><InfomailDesignerPage /></RequireInfomails>} />
        </Route>
        {/* Frühere Adressen /orga… (Lesezeichen) */}
        <Route path="/orga/*" element={<RedirectOldOrga />} />

        {/* Addon-Oberfläche unter dem Backend-Menü (Einstellungen → Addons, Darstellung "unter dem Backend-Menü"). Nur angemeldet; welche
            Einträge es gibt, filtert /api/plugins/dock nach Rolle, die Rechte prüft die Oberfläche des Addons selbst. */}
        <Route element={<RequireAuth><LazyArea><AdminLayout /></LazyArea></RequireAuth>}>
          <Route path="/admin/addons/open/:addon/:id" element={<AddonEmbedPage />} />
        </Route>

        <Route element={<RequireEventArea><LazyArea><AdminLayout /></LazyArea></RequireEventArea>}>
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

        <Route element={<RequireAdmin><LazyArea><AdminLayout /></LazyArea></RequireAdmin>}>
          <Route path="/admin/users" element={<UsersAdminPage />} />
          <Route path="/admin/locations" element={<LocationsAdminPage />} />
          <Route path="/admin/location-reports" element={<LocationReportsPage />} />
          <Route path="/admin/pages" element={<PagesAdminPage />} />
          <Route path="/admin/settings" element={<SettingsAdminPage />} />
          <Route path="/admin/settings/design" element={<DesignAdminPage />} />
          <Route path="/admin/settings/color-schemes" element={<ColorSchemesAdminPage />} />
          <Route path="/admin/settings/website" element={<SettingsWebsitePage />} />
          <Route path="/admin/settings/info-banners" element={<SettingsInfoBannersPage />} />
          <Route path="/admin/settings/stripe" element={<SettingsStripePage />} />
          <Route path="/admin/settings/storage" element={<SettingsStoragePage />} />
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
      </DialogProvider>
    </ConsentProvider>
  )
}
