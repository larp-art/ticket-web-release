import DOMPurify from 'dompurify'

// Zweite Verteidigungslinie zusätzlich zum serverseitigen Sanitizing beim Speichern
// (ContentSanitizer im Backend) — schützt auch gegen Alt-Daten, die vor Einführung des
// serverseitigen Sanitizings gespeichert wurden.
export function sanitizeHtml(html: string): string {
  return DOMPurify.sanitize(html)
}
