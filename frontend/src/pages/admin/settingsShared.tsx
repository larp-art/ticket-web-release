import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import MaterialIcon, { type MaterialIconName } from '../../components/MaterialIcon'

// Gemeinsame Styling-Konstanten für alle Einstellungen-Unterseiten (Website/Admin/Events/
// Tickets/User/Location) — vermeidet Duplizierung der immer gleichen Input/Button-Klassen.
export const inpCls = "px-[0.6rem] py-[0.4rem] bg-ac-raised border border-ac-line-strong rounded text-fg-strong text-sm"
export const btnCls = "px-5 py-2 bg-red text-white border-0 rounded text-sm font-semibold cursor-pointer"

// Felder für fremde Adressen, Namen und API-Schlüssel (Location-Hubs, Partner-Kalender): Browser und Passwortmanager
// (Chrome, Firefox, Bitwarden, 1Password, LastPass) sollen hier nichts eintragen. Sonst hält der Browser das Formular
// für eine Anmeldung und schreibt die gespeicherte Mailadresse ins Feld vor dem Schlüssel.
export const noAutofill = { autoComplete: 'off', 'data-bwignore': 'true', 'data-1p-ignore': 'true', 'data-lpignore': 'true', 'data-form-type': 'other' } as const
// Für Schlüsselfelder: "new-password" heißt für den Browser „keine gespeicherte Anmeldung einsetzen“.
export const noAutofillSecret = { ...noAutofill, autoComplete: 'new-password' } as const

export interface SettingsTileData { to: string; icon: MaterialIconName; titleKey: string; descKey: string }

// Verlinkende Kachel auf eine eigenständige Unterseite (z.B. Rollen & Rechte, Addons) — im
// Unterschied zu einem <section>-Abschnitt mit eigenem Inhalt direkt auf der Seite.
export function SettingsTile({ tile }: { tile: SettingsTileData }) {
  const { t } = useTranslation()
  return (
    <Link to={tile.to}
      className="flex items-center gap-3 bg-surface border border-border rounded-lg px-5 py-4 no-underline hover:border-ac-fill-dim transition-colors">
      <MaterialIcon name={tile.icon} size={26} className="shrink-0 text-content" />
      <div>
        <div className="text-[0.95rem] font-semibold text-content">{t(tile.titleKey)}</div>
        <div className="text-[0.8rem] text-muted">{t(tile.descKey)}</div>
      </div>
    </Link>
  )
}
