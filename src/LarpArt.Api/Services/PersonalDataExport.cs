using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

// DSGVO-Auskunft (Art. 15) und Datenübertragbarkeit (Art. 20): alle personenbezogenen Daten zu einer E-Mail-Adresse in dieser
// Instanz — Benutzerkonto, Anmeldungen über alle Veranstaltungen, Mails an die Adresse und weitere Tabellen mit Bezug zur
// Adresse oder zum Konto. Ausgeliefert als ZIP mit JSON (maschinenlesbar) und HTML (zum Lesen).
//
// Bewusst NICHT enthalten: Geheimnisse (Passwort-Hash, SecurityStamp, 2FA-Schlüssel und Wiederherstellungscodes aus
// AspNetUserTokens, Token-Hashes vertrauter Geräte, Signaturschlüssel der Check-In-Sitzungen, Zugangscode/CryptCode und
// Check-In-Token der Tickets) sowie Daten anderer Personen (Übertragungsnotiz mit Empfängerdaten, wer eine Aktion ausgeführt
// hat, Inhalte, die jemand als Orga-Mitglied über andere angelegt hat — davon nur Anzahlen).
public static class PersonalDataExport
{
    public const int FormatVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        // Umlaute lesbar lassen — die Datei ist ein Download, kein HTML-Kontext
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Baut die Auskunft als JSON-Text.</summary>
    public static async Task<string> BuildJsonAsync(AppDbContext db, string email, string siteUrl, DateTime nowUtc, CancellationToken ct = default)
    {
        var mail = email.Trim().ToLowerInvariant();
        var siteName = await db.SiteSettings.AsNoTracking().Select(s => s.SiteName).FirstOrDefaultAsync(ct);

        // ── Anmeldungen (Tickets) mit dieser Adresse, auch gelöschte ──────────────
        var regs = await db.Registrations.AsNoTracking()
            .Include(r => r.Event)
            .Include(r => r.Discounts)
            .Where(r => r.Email.ToLower() == mail)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(ct);
        var regIds = regs.Select(r => r.Id).ToList();
        var eventIds = regs.Select(r => r.EventId).Distinct().ToList();

        var categories = await db.EventParticipantCategories.AsNoTracking()
            .Where(c => eventIds.Contains(c.EventId))
            .ToDictionaryAsync(c => c.Id, ct);
        var bookings = await db.EventAdditionalBookings.AsNoTracking()
            .Where(b => eventIds.Contains(b.EventId))
            .ToDictionaryAsync(b => b.Id, ct);
        var fields = await db.RegistrationFields.AsNoTracking()
            .Where(f => eventIds.Contains(f.EventId))
            .ToDictionaryAsync(f => f.Id.ToString(), f => f.Label, StringComparer.OrdinalIgnoreCase, ct);
        var addons = await db.RegistrationAddons.AsNoTracking()
            .Where(a => regIds.Contains(a.RegistrationId))
            .OrderBy(a => a.CreatedAt)
            .ToListAsync(ct);
        var rooms = await db.DistributionAssignments.AsNoTracking()
            .Include(a => a.Room).ThenInclude(r => r.Position)
            .Where(a => regIds.Contains(a.RegistrationId))
            .ToListAsync(ct);
        var markers = await db.DistributionMarkers.AsNoTracking()
            .Include(m => m.Position)
            .Where(m => regIds.Contains(m.RegistrationId))
            .ToListAsync(ct);
        var characterChanges = await db.RegistrationCharacterChanges.AsNoTracking()
            .Where(c => regIds.Contains(c.RegistrationId))
            .OrderBy(c => c.ChangedAt)
            .ToListAsync(ct);
        var paymentOperations = await db.PaymentOperations.AsNoTracking()
            .Where(o => regIds.Contains(o.RegistrationId))
            .OrderBy(o => o.CreatedAt)
            .ToListAsync(ct);
        var campGroups = new Dictionary<Guid, CampGroupLookup>();
        foreach (var eventId in eventIds)
            campGroups[eventId] = await CampGroupLookup.LoadAsync(db, eventId, ct);
        var applications = await db.CharacterApplications.AsNoTracking()
            .Where(a => (a.RegistrationId != null && regIds.Contains(a.RegistrationId.Value)) || a.Email.ToLower() == mail)
            .OrderBy(a => a.CreatedAt)
            .ToListAsync(ct);
        var checkInOps = await db.CheckInOperations.AsNoTracking()
            .Where(o => o.RegistrationId != null && regIds.Contains(o.RegistrationId.Value))
            .OrderBy(o => o.ClientTime)
            .ToListAsync(ct);
        var conflicts = await db.CheckInConflicts.AsNoTracking()
            .Where(c => c.RegistrationId != null && regIds.Contains(c.RegistrationId.Value))
            .OrderBy(c => c.CreatedAt)
            .ToListAsync(ct);

        var registrations = regs.Select(r =>
        {
            categories.TryGetValue(r.ParticipantCategoryId, out var category);
            var room = rooms.FirstOrDefault(a => a.RegistrationId == r.Id);
            var marker = markers.FirstOrDefault(m => m.RegistrationId == r.Id);
            var camps = campGroups[r.EventId];
            var campGroupId = camps.Resolve(r.CampGroupId, r.AssignedGroup);
            return new
            {
                r.Id,
                Event = new { r.Event.Title, r.Event.StartDate, r.Event.EndDate },
                r.TicketNumber,
                r.Status,
                r.CreatedAt,
                r.IsDeleted,
                r.DeletedAt,
                r.FirstName,
                r.LastName,
                r.Email,
                r.Address,
                r.BirthDate,
                Category = category == null ? null : new { category.Name, category.Price },
                r.CategoryInfo,
                r.ImportantInfo,
                r.AgbAccepted,
                CustomFields = CustomFieldAnswers(r.CustomFieldAnswersJson, fields),
                Character = new
                {
                    Name = r.CharacterName, Group = r.CharacterGroup, Type = r.CharacterType,
                    Description = r.CharacterDescription, ImageUrl = r.CharacterImageUrl,
                    Changes = characterChanges.Where(c => c.RegistrationId == r.Id)
                        .Select(c => new { c.ChangedAt, ByYou = c.ByParticipant, c.Field, c.OldValue, c.NewValue }).ToList(),
                },
                AssignedGroup = r.AssignedGroup,
                CampGroup = camps.Groups.FirstOrDefault(g => g.Id == campGroupId)?.Name,
                Room = new
                {
                    Assigned = r.AssignedRoom,
                    Distribution = room == null ? null : new { Room = room.Room.Name, Position = room.Room.Position?.Name, Bed = room.SlotIndex + 1 },
                    Map = marker == null ? null : new { Position = marker.Position.Name, marker.X, marker.Y },
                },
                AdditionalBookings = BookedAddons(r.AdditionalBookingIdsJson, bookings),
                SelfServiceBookings = addons.Where(a => a.RegistrationId == r.Id).Select(a =>
                {
                    var b = bookings.GetValueOrDefault(a.AdditionalBookingId);
                    return new { b?.Name, b?.Price, a.Status, a.WaitlistPosition, a.CreatedAt };
                }).ToList(),
                Discounts = r.Discounts.OrderBy(d => d.CreatedAt).Select(d => new { d.Label, d.Amount, d.Reason, d.CreatedAt }).ToList(),
                Payment = new
                {
                    r.PaidAmount, r.PaidSurcharge, r.PaidDeposit, r.DepositReturned, r.DepositNote,
                    // Einzeln erfasste Zahlungen mit Vorgangskennung (z. B. Bankabgleich); die Kennung selbst ist rein technisch
                    Recorded = paymentOperations.Where(o => o.RegistrationId == r.Id).Select(o => new { o.Amount, o.CreatedAt }).ToList(),
                    r.DiscountLabel, r.DiscountAmount, r.LateFeeAmount, r.LateFeeAppliedAt, r.AddonCancellationFee, r.PaymentPeriodStartedAt,
                },
                r.InvalidatedAt,
                r.InvalidReason,
                r.ApplicationRequestedAt,
                CheckIn = new
                {
                    r.CheckedIn, r.CheckedInAt, r.CheckedOut, r.CheckedOutAt,
                    // Ablauf am Einlass ohne die ausführende Person (deren Daten gehören nicht in diese Auskunft)
                    History = checkInOps.Where(o => o.RegistrationId == r.Id)
                        .Select(o => new { o.Type, o.Result, Time = o.ClientTime, o.Offline }).ToList(),
                    Conflicts = conflicts.Where(c => c.RegistrationId == r.Id)
                        .Select(c => new { c.Code, c.Status, c.CreatedAt, c.ResolvedAt }).ToList(),
                },
                CharacterApplications = applications.Where(a => a.RegistrationId == r.Id).Select(ApplicationView).ToList(),
            };
        }).ToList();

        var otherApplications = applications
            .Where(a => a.RegistrationId == null || !regIds.Contains(a.RegistrationId.Value))
            .Select(ApplicationView).ToList();

        // ── Mails an diese Adresse (nur Betreff, Zeitpunkt, Status — keine Inhalte) ─
        var cryptCodes = regs.Select(r => r.CryptCode).Where(c => !string.IsNullOrEmpty(c)).ToList();
        var mails = (await db.EmailOutbox.AsNoTracking()
                .Where(e => e.To.ToLower() == mail)
                .OrderBy(e => e.CreatedAt)
                .Select(e => new { e.Subject, e.EmailType, e.Status, e.CreatedAt, e.SentAt })
                .ToListAsync(ct))
            .Select(e => new { Subject = Redact(e.Subject, cryptCodes), e.EmailType, e.Status, e.CreatedAt, e.SentAt })
            .ToList();

        var invitations = await db.EventInvitations.AsNoTracking()
            .Where(i => i.Email.ToLower() == mail)
            .Join(db.Events, i => i.EventId, e => e.Id, (i, e) => new { Event = e.Title, i.InvitedAt, i.InvitationSent, i.SentAt })
            .ToListAsync(ct);

        // Einladungen zum Benutzerkonto: wer eingeladen hat, gehört nicht hierher
        var accountInvitations = await db.InvitationTokens.AsNoTracking()
            .Where(t => (t.RestrictToEmail != null && t.RestrictToEmail.ToLower() == mail) || (t.UsedByEmail != null && t.UsedByEmail.ToLower() == mail))
            .OrderBy(t => t.CreatedAt)
            .Select(t => new { t.CreatedAt, t.ExpiresAt, t.UsedAt, UsedByThisAddress = t.UsedByEmail != null && t.UsedByEmail.ToLower() == mail })
            .ToListAsync(ct);

        // Rollen im Orga-Bereich, in denen die Person als Darsteller*in eingetragen ist
        var orgaCharacters = await db.OrgaCharacters.AsNoTracking()
            .Where(c => (c.PlayerEmail != null && c.PlayerEmail.ToLower() == mail) || (c.RegistrationId != null && regIds.Contains(c.RegistrationId.Value)))
            .OrderBy(c => c.CreatedAt)
            .Select(c => new { Character = c.Name, c.Role, c.CharacterType, c.PlayerName, c.PlayerEmail, c.PlayerPhone, c.PlayerNotes, c.CreatedAt, c.UpdatedAt })
            .ToListAsync(ct);

        var exportRequests = await db.DataExportRequests.AsNoTracking()
            .Where(x => x.Email == mail)
            .OrderBy(x => x.CreatedAt)
            .Select(x => new { x.CreatedAt, x.ExpiresAt, x.DownloadedAt })
            .ToListAsync(ct);

        var export = new
        {
            Meta = new
            {
                Title = "Auskunft über gespeicherte personenbezogene Daten (Art. 15 und Art. 20 DSGVO)",
                FormatVersion,
                GeneratedAt = nowUtc,
                SiteName = string.IsNullOrWhiteSpace(siteName) ? null : siteName,
                SiteUrl = siteUrl,
                Email = mail,
                Notes = new[]
                {
                    "Zeitstempel in UTC; Beginn und Ende von Veranstaltungen als Ortszeit der Veranstaltung.",
                    "Nicht enthalten sind Zugangsgeheimnisse (Passwort-Hash, Sicherheitsstempel, Schlüssel und Wiederherstellungscodes der Zwei-Faktor-Anmeldung, Zugangscode und Check-In-Kennung der Tickets) sowie Daten anderer Personen.",
                },
            },
            Account = await AccountAsync(db, mail, ct),
            Registrations = registrations,
            OtherCharacterApplications = otherApplications,
            Emails = mails,
            EventInvitations = invitations,
            AccountInvitations = accountInvitations,
            OrgaCharacters = orgaCharacters,
            DataExportRequests = exportRequests,
        };
        return JsonSerializer.Serialize(export, JsonOptions);
    }

    private static object ApplicationView(CharacterApplication a) => new
    {
        a.Title, a.Name, a.Email, a.Category, a.CharacterType, a.Description,
        Images = a.ImageUrls,
        a.Status, a.IsAdmitted, a.ReviewNote, a.CreatedAt,
    };

    // Benutzerkonto mit dieser Adresse — ohne Geheimnisse; dazu, was am Konto hängt
    private static async Task<object?> AccountAsync(AppDbContext db, string mail, CancellationToken ct)
    {
        var normalized = mail.ToUpperInvariant();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);
        if (user == null) return null;
        var uid = user.Id;

        var roles = await db.UserRoles.Where(ur => ur.UserId == uid)
            .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => r.Name)
            .OrderBy(n => n).ToListAsync(ct);
        // Freigabelisten: wo dieses Konto persönlich eingetragen ist (über Rollen siehe Roles)
        var eventAccess = await (
            from a in db.EventAccesses
            join e in db.Events on a.EventId equals e.Id
            where a.UserId == uid
            orderby a.CreatedAt
            select new { Event = e.Title, a.Rights, a.CreatedAt, Creator = e.CreatedByUserId == uid }).ToListAsync(ct);
        var logins = await db.UserLogins.Where(l => l.UserId == uid)
            .Select(l => new { l.LoginProvider, l.ProviderDisplayName }).ToListAsync(ct);
        var devices = await db.TrustedDevices.AsNoTracking().Where(d => d.UserId == uid)
            .OrderBy(d => d.CreatedAt)
            .Select(d => new { d.Label, d.CreatedAt, d.LastUsedAt, d.ExpiresAt }).ToListAsync(ct);
        var orders = await db.Orders.AsNoTracking().Where(o => o.UserId == uid)
            .OrderBy(o => o.CreatedAt)
            .Select(o => new
            {
                o.Status, o.CreatedAt, o.ConfirmedAt, o.CreatedFromIp,
                Tickets = o.Tickets.Select(t => new { TicketType = t.TicketType.Name, t.Category, t.TicketCode, t.CreatedAt }).ToList(),
            }).ToListAsync(ct);
        var ticketApplications = await db.TicketApplications.AsNoTracking().Where(a => a.UserId == uid)
            .OrderBy(a => a.SubmittedAt)
            .Select(a => new
            {
                PrimaryTicketType = a.PrimaryTicketType.Name,
                SecondaryTicketType = a.SecondaryTicketType != null ? a.SecondaryTicketType.Name : null,
                a.Status, a.ApplicationText, a.AdminNotes, a.SubmittedAt, a.DecidedAt,
            }).ToListAsync(ct);
        var prefs = await db.OrgaUserPrefs.AsNoTracking().Where(p => p.UserId == uid)
            .Select(p => new { p.PrefsJson, p.UpdatedAt }).FirstOrDefaultAsync(ct);
        var sessions = await db.CheckInDeviceSessions.AsNoTracking().Where(s => s.UserId == uid)
            .OrderBy(s => s.IssuedAt)
            .Select(s => new { s.DeviceId, s.IssuedAt, s.ExpiresAt }).ToListAsync(ct);
        // Aktionen als Helfer*in am Einlass — ohne die betroffene Anmeldung, die gehört einer anderen Person
        var operations = await db.CheckInOperations.AsNoTracking().Where(o => o.UserId == uid || o.UploadedByUserId == uid)
            .OrderBy(o => o.ClientTime)
            .Select(o => new { o.Type, o.Result, Time = o.ClientTime, o.ReceivedAt, o.Offline, PerformedByThisAccount = o.UserId == uid })
            .ToListAsync(ct);

        return new
        {
            user.Id,
            user.UserName,
            user.Email,
            user.EmailConfirmed,
            user.FirstName,
            user.LastName,
            user.PhoneNumber,
            user.PhoneNumberConfirmed,
            user.CreatedAt,
            Roles = roles,
            EventAccess = eventAccess.Select(a => new { a.Event, Rights = EventAccess.Effective(a.Rights).ToString(), a.CreatedAt, a.Creator }),
            user.TwoFactorEnabled,
            user.TwoFactorMethod,
            user.MustChangePassword,
            user.UnlimitedTickets,
            user.LockoutEnabled,
            user.LockoutEnd,
            user.AccessFailedCount,
            ExternalLogins = logins,
            TrustedDevices = devices,
            Orders = orders,
            TicketApplications = ticketApplications,
            OrgaDashboardPreferences = prefs,
            StaffActivity = new
            {
                CheckInSessions = sessions,
                CheckInOperations = operations,
                CheckInDevicesCreated = await db.CheckInDevices.CountAsync(d => d.CreatedByUserId == uid, ct),
                CheckInConflictsResolved = await db.CheckInConflicts.CountAsync(c => c.ResolvedByUserId == uid, ct),
                OrgaAreasCreated = await db.OrgaAreas.CountAsync(a => a.CreatedByUserId == uid, ct),
                OrgaItemsCreated = await db.OrgaItems.CountAsync(i => i.CreatedByUserId == uid, ct),
                OrgaItemsLastEdited = await db.OrgaItems.CountAsync(i => i.UpdatedByUserId == uid, ct),
                OrgaItemsOpened = await db.OrgaItemUsages.CountAsync(u => u.UserId == uid, ct),
                OrgaFinanceEntriesCreated = await db.OrgaFinanceEntries.CountAsync(e => e.CreatedByUserId == uid, ct),
                LocationDocumentsUploaded = await db.LocationDocuments.CountAsync(d => d.UploadedByUserId == uid, ct),
                LocationReportsWritten = await db.LocationReports.Where(r => r.AuthorUserId == uid).OrderBy(r => r.VisitFrom)
                    .Select(r => new { r.Title, Location = r.Location.Name, r.VisitFrom, r.CreatedAt }).ToListAsync(ct),
            },
        };
    }

    // Antworten auf die frei definierten Formularfelder: Feld-Id → Text oder Liste (Mehrfachauswahl)
    private static List<object> CustomFieldAnswers(string? json, Dictionary<string, string> labels)
    {
        var result = new List<object>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return result;
            foreach (var answer in doc.RootElement.EnumerateObject())
            {
                var value = answer.Value.ValueKind switch
                {
                    JsonValueKind.Array => string.Join(", ", answer.Value.EnumerateArray().Select(v => v.ToString())),
                    JsonValueKind.Null => "",
                    _ => answer.Value.ToString(),
                };
                result.Add(new { Field = labels.GetValueOrDefault(answer.Name, answer.Name), Answer = value });
            }
        }
        catch (JsonException) { }
        return result;
    }

    // Bei der Anmeldung (oder von der Orga) gewählte Zusatzbuchungen
    private static List<object> BookedAddons(string? json, Dictionary<Guid, EventAdditionalBooking> bookings)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            var ids = JsonSerializer.Deserialize<List<Guid>>(json) ?? [];
            return ids.Select(id => bookings.TryGetValue(id, out var b)
                ? (object)new { b.Name, b.Price }
                : new { Name = (string?)null, Price = (decimal?)null }).ToList();
        }
        catch (JsonException) { return []; }
    }

    private static string Redact(string text, List<string> secrets) =>
        secrets.Aggregate(text, (s, secret) => s.Replace(secret, "••••••", StringComparison.OrdinalIgnoreCase));

    // ── Ausgabe ────────────────────────────────────────────────────────────────

    /// <summary>ZIP mit auskunft.json und auskunft.html.</summary>
    public static byte[] Zip(string json)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string content)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var stream = entry.Open();
                var bytes = new UTF8Encoding(false).GetBytes(content);
                stream.Write(bytes, 0, bytes.Length);
            }
            Add("auskunft.json", json);
            Add("auskunft.html", RenderHtml(json));
        }
        return ms.ToArray();
    }

    public static string FileName(DateTime nowUtc) => $"dsgvo-auskunft-{nowUtc:yyyy-MM-dd}.zip";

    // Beschriftungen für die lesbare Fassung; fehlende Schlüssel werden aus dem camelCase-Namen gebildet
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["meta"] = "Über diese Auskunft", ["title"] = "Titel", ["formatVersion"] = "Formatversion", ["generatedAt"] = "Erstellt am",
        ["siteName"] = "Seite", ["siteUrl"] = "Adresse der Seite", ["email"] = "E-Mail-Adresse", ["notes"] = "Hinweise",
        ["account"] = "Benutzerkonto", ["userName"] = "Benutzername", ["emailConfirmed"] = "E-Mail bestätigt",
        ["firstName"] = "Vorname", ["lastName"] = "Nachname", ["phoneNumber"] = "Telefon", ["phoneNumberConfirmed"] = "Telefon bestätigt",
        ["createdAt"] = "Angelegt am", ["roles"] = "Rollen", ["eventAccess"] = "Freigegebene Veranstaltungen", ["rights"] = "Rechte", ["creator"] = "Selbst angelegt", ["twoFactorEnabled"] = "Zwei-Faktor-Anmeldung aktiv",
        ["twoFactorMethod"] = "Zweiter Faktor", ["mustChangePassword"] = "Passwortwechsel verlangt", ["unlimitedTickets"] = "Unbegrenzte Tickets",
        ["lockoutEnabled"] = "Sperre bei Fehlversuchen möglich", ["lockoutEnd"] = "Gesperrt bis", ["accessFailedCount"] = "Fehlgeschlagene Anmeldungen",
        ["externalLogins"] = "Externe Anmeldungen", ["trustedDevices"] = "Vertraute Geräte", ["label"] = "Bezeichnung",
        ["lastUsedAt"] = "Zuletzt benutzt", ["expiresAt"] = "Gültig bis", ["orders"] = "Bestellungen", ["tickets"] = "Tickets",
        ["ticketApplications"] = "Ticket-Bewerbungen", ["orgaDashboardPreferences"] = "Einstellungen Orga-Bereich",
        ["staffActivity"] = "Tätigkeit als Orga/Helfer*in", ["checkInSessions"] = "Anmeldungen an Check-In-Geräten",
        ["checkInOperations"] = "Aktionen am Check-In", ["registrations"] = "Anmeldungen (Tickets)", ["event"] = "Veranstaltung",
        ["startDate"] = "Beginn", ["endDate"] = "Ende", ["ticketNumber"] = "Ticketnummer", ["status"] = "Status",
        ["isDeleted"] = "Gelöscht", ["deletedAt"] = "Gelöscht am", ["address"] = "Anschrift", ["birthDate"] = "Geburtsdatum",
        ["category"] = "Ticketart", ["name"] = "Name", ["price"] = "Preis", ["categoryInfo"] = "Angabe zur Ticketart",
        ["importantInfo"] = "Wichtige Hinweise", ["agbAccepted"] = "AGB akzeptiert", ["customFields"] = "Weitere Angaben",
        ["field"] = "Feld", ["answer"] = "Antwort", ["character"] = "Charakter", ["group"] = "Gruppe", ["type"] = "Art",
        ["description"] = "Beschreibung", ["imageUrl"] = "Bild", ["assignedGroup"] = "Zugeteilte Gruppe", ["room"] = "Zimmer",
        ["assigned"] = "Zugeteilt", ["distribution"] = "Spielerverteilung", ["position"] = "Bereich", ["bed"] = "Platz",
        ["additionalBookings"] = "Zusatzbuchungen", ["selfServiceBookings"] = "Nachgebuchte Zusatzbuchungen",
        ["waitlistPosition"] = "Wartelistenplatz", ["discounts"] = "Rabatte", ["amount"] = "Betrag", ["reason"] = "Begründung",
        ["payment"] = "Zahlung", ["recorded"] = "Erfasste Zahlungen", ["paidAmount"] = "Gezahlt", ["paidSurcharge"] = "Davon Zuschlag", ["paidDeposit"] = "Davon Kaution",
        ["depositReturned"] = "Kaution zurück", ["depositNote"] = "Notiz zur Kaution", ["discountLabel"] = "Rabatt",
        ["discountAmount"] = "Rabattbetrag", ["lateFeeAmount"] = "Spätzahlerzuschlag", ["lateFeeAppliedAt"] = "Zuschlag angewendet am",
        ["paymentPeriodStartedAt"] = "Zahlungsfrist ab", ["invalidatedAt"] = "Für ungültig erklärt am", ["invalidReason"] = "Grund",
        ["applicationRequestedAt"] = "Bewerbung angefordert am", ["checkIn"] = "Check-in", ["checkedIn"] = "Eingecheckt",
        ["checkedInAt"] = "Eingecheckt am", ["checkedOut"] = "Ausgecheckt", ["checkedOutAt"] = "Ausgecheckt am",
        ["history"] = "Verlauf", ["result"] = "Ergebnis", ["time"] = "Zeitpunkt", ["offline"] = "Offline", ["conflicts"] = "Konflikte",
        ["resolvedAt"] = "Geklärt am", ["characterApplications"] = "Charakter-Bewerbungen", ["images"] = "Bilder",
        ["reviewNote"] = "Rückmeldung der Orga", ["otherCharacterApplications"] = "Weitere Charakter-Bewerbungen",
        ["emails"] = "E-Mails an diese Adresse", ["subject"] = "Betreff", ["emailType"] = "Art der Mail", ["sentAt"] = "Gesendet am",
        ["eventInvitations"] = "Einladungen zu Veranstaltungen", ["invitedAt"] = "Eingeladen am", ["invitationSent"] = "Einladung verschickt",
        ["accountInvitations"] = "Einladungen zum Benutzerkonto", ["usedAt"] = "Eingelöst am", ["usedByThisAddress"] = "Von dieser Adresse eingelöst",
        ["orgaCharacters"] = "Rollen im Orga-Bereich", ["role"] = "Funktion", ["characterType"] = "Charaktertyp",
        ["playerName"] = "Darsteller*in", ["playerEmail"] = "E-Mail", ["playerPhone"] = "Telefon", ["playerNotes"] = "Notizen",
        ["updatedAt"] = "Geändert am", ["dataExportRequests"] = "Angeforderte Auskünfte", ["downloadedAt"] = "Heruntergeladen am",
    };

    /// <summary>Lesbare Fassung der Auskunft: dieselben Daten wie im JSON als verschachtelte Tabellen, alle Werte kodiert.</summary>
    public static string RenderHtml(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"de\"><head><meta charset=\"utf-8\"><title>Datenauskunft</title><style>")
          .Append("body{font-family:Arial,sans-serif;color:#222;max-width:960px;margin:0 auto;padding:24px;line-height:1.4}")
          .Append("h1{font-size:1.5em}h2{font-size:1.15em;margin-top:2em;border-bottom:2px solid #8b0000;padding-bottom:4px}")
          .Append("table{border-collapse:collapse;width:100%;margin:4px 0}th,td{border:1px solid #ddd;padding:4px 8px;vertical-align:top;text-align:left}")
          .Append("th{background:#f6f6f6;width:30%;font-weight:600}.item{margin:10px 0;padding-left:8px;border-left:3px solid #ccc}.empty{color:#888}")
          .Append("</style></head><body>");
        var title = root.TryGetProperty("meta", out var meta) && meta.TryGetProperty("title", out var t) ? t.GetString() : "Datenauskunft";
        sb.Append("<h1>").Append(WebUtility.HtmlEncode(title)).Append("</h1>");
        foreach (var section in root.EnumerateObject())
        {
            sb.Append("<h2>").Append(WebUtility.HtmlEncode(Label(section.Name))).Append("</h2>");
            AppendValue(sb, section.Value);
        }
        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static void AppendValue(StringBuilder sb, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                sb.Append("<table>");
                foreach (var p in value.EnumerateObject())
                {
                    if (p.Value.ValueKind == JsonValueKind.Null) continue;
                    sb.Append("<tr><th>").Append(WebUtility.HtmlEncode(Label(p.Name))).Append("</th><td>");
                    AppendValue(sb, p.Value);
                    sb.Append("</td></tr>");
                }
                sb.Append("</table>");
                break;
            case JsonValueKind.Array:
                var items = value.EnumerateArray().ToList();
                if (items.Count == 0) { sb.Append("<span class=\"empty\">keine</span>"); break; }
                if (items.All(i => i.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)))
                {
                    sb.Append(string.Join("<br>", items.Select(i => WebUtility.HtmlEncode(Scalar(i)))));
                    break;
                }
                foreach (var item in items)
                {
                    sb.Append("<div class=\"item\">");
                    AppendValue(sb, item);
                    sb.Append("</div>");
                }
                break;
            case JsonValueKind.Null:
                sb.Append("<span class=\"empty\">—</span>");
                break;
            default:
                sb.Append(WebUtility.HtmlEncode(Scalar(value)));
                break;
        }
    }

    private static string Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => "ja",
        JsonValueKind.False => "nein",
        JsonValueKind.Null => "—",
        JsonValueKind.String when value.TryGetDateTime(out var dt) => dt.ToString(dt.TimeOfDay == TimeSpan.Zero ? "dd.MM.yyyy" : "dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
        JsonValueKind.String => value.GetString() ?? "",
        _ => value.GetRawText(),
    };

    private static string Label(string key)
    {
        if (Labels.TryGetValue(key, out var label)) return label;
        // camelCase → "Camel case"
        var sb = new StringBuilder();
        foreach (var c in key)
        {
            if (char.IsUpper(c) && sb.Length > 0) sb.Append(' ').Append(char.ToLowerInvariant(c));
            else sb.Append(sb.Length == 0 ? char.ToUpperInvariant(c) : c);
        }
        return sb.ToString();
    }

    // ── Hilfen für die Selbstauskunft auf "Meine Buchung" ─────────────────────

    /// <summary>Zufälliges Download-Token (256 Bit, URL-tauglich). Gespeichert wird nur <see cref="HashToken"/>.</summary>
    public static string NewToken() => Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    public static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim()))).ToLowerInvariant();

    /// <summary>Adresse für die Rückmeldung im Browser abkürzen: "max@example.com" → "m***@e***.com".</summary>
    public static string MaskEmail(string email)
    {
        var at = email.LastIndexOf('@');
        if (at <= 0) return "***";
        var local = email[..at];
        var domain = email[(at + 1)..];
        var dot = domain.LastIndexOf('.');
        var host = dot > 0 ? domain[..dot] : domain;
        var tld = dot > 0 ? domain[dot..] : "";
        return $"{local[0]}***@{(host.Length > 0 ? host[0] : '*')}***{tld}";
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
