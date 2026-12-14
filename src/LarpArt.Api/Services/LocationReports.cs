using LarpArt.Domain.Entities;
using LarpArt.Localization;

namespace LarpArt.Api.Services;

public record LocationReportOptionRequest(string Name, string? Price, string? Notes, bool Booked);

public record LocationReportRequest(
    Guid LocationId, Guid? EventId, DateOnly VisitFrom, DateOnly? VisitTo, string Title, string? Text,
    int? Attendance, int? IdealMin, int? IdealMax, string? IdealNotes,
    int? RatingOverall, int? RatingCommunication, int? RatingAccommodation, int? RatingGrounds, int? RatingCatering, int? RatingValue,
    bool? WouldBookAgain, string? CommunicationNotes, string? Surroundings, string? Pros, string? Cons, string? Tips,
    List<LocationReportOptionRequest>? Options);

/// <summary>Filter für die Aufschlüsselung: Location, Autor, Zeitraum (Aufenthalt überschneidet ihn), Veranstaltung.</summary>
public record LocationReportFilter(Guid? LocationId = null, Guid? AuthorId = null, DateOnly? From = null, DateOnly? To = null, Guid? EventId = null);

public record LocationReportRatings(double? Overall, double? Communication, double? Accommodation, double? Grounds, double? Catering, double? Value);

/// <summary>Eine Gruppe der Aufschlüsselung (eine Location, ein Autor, ein Jahr oder ein Monat).</summary>
public record LocationReportGroup(string Key, string Label, int Count, LocationReportRatings Ratings,
    double? IdealMin, double? IdealMax, double? Attendance, int BookAgainYes, int BookAgainNo, DateOnly FirstVisit, DateOnly LastVisit);

/// <summary>Prüfen, Übernehmen, Filtern und Aufschlüsseln von Location-Berichten.</summary>
public static class LocationReports
{
    public const int MaxText = 20_000;
    public const int MaxOptions = 50;
    public static readonly string[] GroupKeys = ["location", "author", "year", "month"];

    /// <summary>Prüft die Anfrage; Fehlertext oder null.</summary>
    public static string? Validate(LocationReportRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Title)) return L.T("locations.report.titleRequired");
        if (r.Title.Trim().Length > 200) return L.T("locations.report.titleTooLong");
        if (r.VisitFrom == default) return L.T("locations.report.visitDateRequired");
        if (r.VisitTo is { } to && to < r.VisitFrom) return L.T("locations.report.visitEndBeforeStart");
        foreach (var (name, v) in new[] { ("locations.report.field.attendance", r.Attendance), ("locations.report.field.idealMin", r.IdealMin), ("locations.report.field.idealMax", r.IdealMax) })
            if (v is < 0 or > 100_000) return L.T("locations.report.peopleRange", ("name", L.T(name)));
        if (r.IdealMin is { } min && r.IdealMax is { } max && min > max) return L.T("locations.report.idealMinAboveMax");
        foreach (var v in new[] { r.RatingOverall, r.RatingCommunication, r.RatingAccommodation, r.RatingGrounds, r.RatingCatering, r.RatingValue })
            if (v is < 1 or > 5) return L.T("locations.report.ratingRange");
        if (r.IdealNotes is { Length: > 2000 }) return L.T("locations.report.idealNotesTooLong");
        foreach (var t in new[] { r.Text, r.CommunicationNotes, r.Surroundings, r.Pros, r.Cons, r.Tips })
            if (t is { Length: > MaxText }) return L.T("locations.report.textTooLong", ("max", MaxText));
        if (r.Options is { Count: > MaxOptions }) return L.T("locations.report.tooManyOptions", ("max", MaxOptions));
        foreach (var o in r.Options ?? [])
        {
            if (string.IsNullOrWhiteSpace(o.Name)) return L.T("locations.report.optionNameRequired");
            if (o.Name.Trim().Length > 200) return L.T("locations.report.optionNameTooLong");
            if (o.Price is { Length: > 100 }) return L.T("locations.report.optionPriceTooLong");
            if (o.Notes is { Length: > 2000 }) return L.T("locations.report.optionNotesTooLong");
        }
        return null;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Übernimmt eine geprüfte Anfrage in den Bericht (Optionen werden ersetzt).</summary>
    public static void Apply(LocationReport report, LocationReportRequest r)
    {
        report.LocationId = r.LocationId;
        report.EventId = r.EventId;
        report.VisitFrom = r.VisitFrom;
        report.VisitTo = r.VisitTo;
        report.Title = r.Title.Trim();
        report.Text = Clean(r.Text);
        report.Attendance = r.Attendance;
        report.IdealMin = r.IdealMin;
        report.IdealMax = r.IdealMax;
        report.IdealNotes = Clean(r.IdealNotes);
        report.RatingOverall = r.RatingOverall;
        report.RatingCommunication = r.RatingCommunication;
        report.RatingAccommodation = r.RatingAccommodation;
        report.RatingGrounds = r.RatingGrounds;
        report.RatingCatering = r.RatingCatering;
        report.RatingValue = r.RatingValue;
        report.WouldBookAgain = r.WouldBookAgain;
        report.CommunicationNotes = Clean(r.CommunicationNotes);
        report.Surroundings = Clean(r.Surroundings);
        report.Pros = Clean(r.Pros);
        report.Cons = Clean(r.Cons);
        report.Tips = Clean(r.Tips);
        report.UpdatedAt = DateTime.UtcNow;
        report.Options.Clear();
        var i = 0;
        foreach (var o in r.Options ?? [])
            report.Options.Add(new LocationReportOption
            {
                Id = Guid.NewGuid(), ReportId = report.Id, Name = o.Name.Trim(), Price = Clean(o.Price), Notes = Clean(o.Notes),
                Booked = o.Booked, SortOrder = i++,
            });
    }

    /// <summary>Filter anwenden. Zeitraum: der Aufenthalt überschneidet [From, To].</summary>
    public static IQueryable<LocationReport> Filter(IQueryable<LocationReport> q, LocationReportFilter f)
    {
        if (f.LocationId is { } loc) q = q.Where(r => r.LocationId == loc);
        if (f.AuthorId is { } author) q = q.Where(r => r.AuthorUserId == author);
        if (f.EventId is { } ev) q = q.Where(r => r.EventId == ev);
        if (f.From is { } from) q = q.Where(r => (r.VisitTo ?? r.VisitFrom) >= from);
        if (f.To is { } to) q = q.Where(r => r.VisitFrom <= to);
        return q;
    }

    private static double? Avg(IEnumerable<int?> values)
    {
        var list = values.Where(v => v.HasValue).Select(v => (double)v!.Value).ToList();
        return list.Count == 0 ? null : Math.Round(list.Average(), 1);
    }

    public static LocationReportRatings Ratings(IReadOnlyCollection<LocationReport> rs) => new(
        Avg(rs.Select(r => r.RatingOverall)), Avg(rs.Select(r => r.RatingCommunication)), Avg(rs.Select(r => r.RatingAccommodation)),
        Avg(rs.Select(r => r.RatingGrounds)), Avg(rs.Select(r => r.RatingCatering)), Avg(rs.Select(r => r.RatingValue)));

    /// <summary>
    /// Aufschlüsselung nach <paramref name="groupBy"/> (location, author, year, month). Gruppen nach Name bzw. neuestes Datum zuerst.
    /// </summary>
    public static List<LocationReportGroup> Summarize(IEnumerable<LocationReport> reports, string groupBy,
        Func<Guid, string> locationName, Func<Guid, string> authorName)
    {
        Func<LocationReport, string> key = groupBy switch
        {
            "author" => r => r.AuthorUserId.ToString(),
            "year" => r => r.VisitFrom.Year.ToString("0000"),
            "month" => r => r.VisitFrom.ToString("yyyy-MM"),
            _ => r => r.LocationId.ToString(),
        };
        Func<string, string> label = groupBy switch
        {
            "author" => k => authorName(Guid.Parse(k)),
            "year" or "month" => k => k,
            _ => k => locationName(Guid.Parse(k)),
        };
        var groups = reports.GroupBy(key).Select(g =>
        {
            var list = g.ToList();
            return new LocationReportGroup(g.Key, label(g.Key), list.Count, Ratings(list),
                Avg(list.Select(r => r.IdealMin)), Avg(list.Select(r => r.IdealMax)), Avg(list.Select(r => r.Attendance)),
                list.Count(r => r.WouldBookAgain == true), list.Count(r => r.WouldBookAgain == false),
                list.Min(r => r.VisitFrom), list.Max(r => r.VisitFrom));
        });
        return groupBy is "year" or "month"
            ? groups.OrderByDescending(g => g.Key).ToList()
            : groups.OrderBy(g => g.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
