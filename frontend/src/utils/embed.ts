import { useLocation } from 'react-router-dom'

// Interne Navigation innerhalb eingebetteter Seiten (siehe EmbedLayout) muss auf den
// /embed-Routen bleiben, sonst lädt ein Klick auf z.B. "Zurück zur Veranstaltung" im
// <iframe> plötzlich die Vollversion mit Navbar/Footer.
export function useEmbedPrefix(): string {
  const location = useLocation()
  return location.pathname.startsWith('/embed') ? '/embed' : ''
}
