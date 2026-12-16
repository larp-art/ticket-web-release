// Charakterbewerbungen. Der Server liefert je Endpunkt einen anderen Ausschnitt, daher drei Stufen statt eines Typs
// mit lauter optionalen Feldern.

/** Bewerbung an einer Anmeldung in der Ticketliste (GET /events/{slug}/registrations: application/applications) */
export interface ApplicationSummary {
  id: string
  // Kurzer Titel (Charaktername oder Konzept), damit sich mehrere Bewerbungen einer Anmeldung unterscheiden
  title: string | null
  // Pending | Accepted | Rejected
  status: string
  // Zulassung, nur bei angenommenen Bewerbungen: false = Zulassung offen
  isAdmitted: boolean
  reviewNote: string | null
  createdAt: string
  characterType: string
  imageUrls: string[]
}

/** Eigene Bewerbung unter "Meine Buchung" (GET /ticket-portal/my-booking): zusätzlich mit dem Bewerbungstext */
export interface OwnApplication extends ApplicationSummary {
  description: string
}

/** Bewerbung in der Detailansicht der Orga (GET /character-applications/{id}) */
export interface ApplicationDetail extends OwnApplication {
  name: string
  email: string
  category: string
  registrationId: string | null
  // Eine andere Bewerbung derselben Anmeldung ist schon zugelassen
  otherAdmitted: boolean
}
