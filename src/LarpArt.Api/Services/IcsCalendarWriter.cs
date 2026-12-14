using System.Globalization;
using System.Text;

namespace LarpArt.Api.Services;

public record IcsEvent(
    string Uid,
    string Title,
    DateTime Start,
    DateTime End,
    bool HasTime,
    string? Description,
    string? Location,
    string? Url);

// Erzeugt einen iCalendar-Feed (RFC 5545) für das Kalender-Abo (GET /api/events/calendar.ics).
// Bewusst ohne Bibliothek — es werden nur VEVENTs mit wenigen Feldern gebraucht.
//
// Zeiten: Start/EndDate enthalten die im Admin eingegebene Ortszeit (Formularwert ohne Zeitzone,
// serverseitig nur als UTC etikettiert). Deshalb werden sie als "floating time" ohne Z/TZID
// ausgegeben — jeder Kalender zeigt damit genau die eingegebene Uhrzeit an. Ganztägige
// Veranstaltungen (HasTime = false) als VALUE=DATE mit exklusivem Enddatum (+1 Tag).
public static class IcsCalendarWriter
{
    public static string Write(string calendarName, IEnumerable<IcsEvent> events, DateTime nowUtc)
    {
        var sb = new StringBuilder();
        void Line(string content) => AppendFolded(sb, content);

        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//Larp-Art//Tickets//DE");
        Line("CALSCALE:GREGORIAN");
        Line("METHOD:PUBLISH");
        Line($"X-WR-CALNAME:{Escape(calendarName)}");
        // Empfohlenes Abrufintervall für abonnierende Kalender (nicht alle halten sich daran).
        Line("REFRESH-INTERVAL;VALUE=DURATION:PT6H");
        Line("X-PUBLISHED-TTL:PT6H");

        var stamp = nowUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        foreach (var ev in events)
        {
            Line("BEGIN:VEVENT");
            Line($"UID:{Escape(ev.Uid)}");
            Line($"DTSTAMP:{stamp}");
            if (ev.HasTime)
            {
                var end = ev.End > ev.Start ? ev.End : ev.Start.AddHours(1);
                Line($"DTSTART:{ev.Start.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)}");
                Line($"DTEND:{end.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)}");
            }
            else
            {
                var endDate = (ev.End.Date >= ev.Start.Date ? ev.End.Date : ev.Start.Date).AddDays(1);
                Line($"DTSTART;VALUE=DATE:{ev.Start.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}");
                Line($"DTEND;VALUE=DATE:{endDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}");
            }
            Line($"SUMMARY:{Escape(ev.Title)}");
            if (!string.IsNullOrWhiteSpace(ev.Description)) Line($"DESCRIPTION:{Escape(ev.Description)}");
            if (!string.IsNullOrWhiteSpace(ev.Location)) Line($"LOCATION:{Escape(ev.Location)}");
            if (!string.IsNullOrWhiteSpace(ev.Url)) Line($"URL:{ev.Url}");
            Line("END:VEVENT");
        }

        Line("END:VCALENDAR");
        return sb.ToString();
    }

    // Textwerte: Backslash, Semikolon, Komma und Zeilenumbrüche maskieren (RFC 5545, 3.3.11).
    public static string Escape(string value) => value
        .Replace("\\", "\\\\")
        .Replace(";", "\\;")
        .Replace(",", "\\,")
        .Replace("\r\n", "\\n")
        .Replace("\n", "\\n")
        .Replace("\r", "\\n");

    // Zeilen länger als 75 Oktette (UTF-8) umbrechen, Folgezeilen mit einem Leerzeichen
    // einleiten; nie mitten in einem Mehrbyte-Zeichen trennen (RFC 5545, 3.1). Zeilenende CRLF.
    private static void AppendFolded(StringBuilder sb, string content)
    {
        var limit = 75;
        var bytes = 0;
        foreach (var rune in content.EnumerateRunes())
        {
            var len = rune.Utf8SequenceLength;
            if (bytes + len > limit)
            {
                sb.Append("\r\n ");
                bytes = 1;
                limit = 75;
            }
            sb.Append(rune.ToString());
            bytes += len;
        }
        sb.Append("\r\n");
    }
}
