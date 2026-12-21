/** Anzeige-Zustand einer Bewerbung: Angenommene sind entweder zugelassen oder ihre Zulassung ist noch offen. */
export type ApplicationState = 'Pending' | 'Rejected' | 'Accepted' | 'AdmissionOpen' | 'Admitted'

/** Ohne Anmeldung (sehr alte Bewerbungen) gibt es keine Zulassung, dann bleibt es bei "Accepted". */
export function applicationState(app: { status: string; isAdmitted?: boolean }, hasBooking = true): ApplicationState {
  if (app.status !== 'Accepted') return app.status as ApplicationState
  return app.isAdmitted ? 'Admitted' : hasBooking ? 'AdmissionOpen' : 'Accepted'
}
