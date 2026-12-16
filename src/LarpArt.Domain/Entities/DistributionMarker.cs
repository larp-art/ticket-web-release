namespace LarpArt.Domain.Entities;

/// <summary>Person, die frei auf dem Lageplan eines Areals liegt (ohne Zimmer). X/Y in Prozent der Bildgröße wie bei Räumen.
/// Entweder Bett oder Platz auf dem Lageplan, nicht beides.</summary>
public class DistributionMarker
{
    public Guid Id { get; set; }
    public Guid PositionId { get; set; }
    public DistributionPosition Position { get; set; } = null!;
    public Guid RegistrationId { get; set; }
    public Registration Registration { get; set; } = null!;
    /// <summary>Gezeichneter Platz (SitePlanShape.Id), auf dem die Person untergebracht ist; null = liegt frei auf dem Plan.
    /// X/Y bleiben gespeichert, damit sie auf dem Plan liegen bleibt, wenn der Platz gelöscht wird.</summary>
    public Guid? ShapeId { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>Gruppenplaner der Fläche: darf über „Meine Buchung“ im Detailplaner (Addon Zeltplaner) auf dieser Fläche planen.
    /// Höchstens <see cref="MaxGroupPlanners"/> je Fläche, nur mit ShapeId.</summary>
    public bool GroupPlanner { get; set; }

    public const int MaxGroupPlanners = 2;
}
