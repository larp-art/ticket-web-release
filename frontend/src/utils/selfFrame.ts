// Das Backend nie in sich selbst anzeigen: landet ein iframe des Backends (z.B. das Postfach unter /admin/postfach) über
// einen Link auf einer Backend-Seite, wechselt stattdessen das ganze Fenster dorthin. Fremde Seiten (anderer Ursprung)
// werfen beim Zugriff auf window.top.location — die sind über frame-ancestors ohnehin ausgesperrt.
export function breakOutOfSelfFrame(): boolean {
  try {
    if (window.top && window.top !== window.self && window.top.location.origin === window.location.origin) {
      window.top.location.replace(window.location.href)
      return true
    }
  } catch { /* anderer Ursprung */ }
  return false
}
