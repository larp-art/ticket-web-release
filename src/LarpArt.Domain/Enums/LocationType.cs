namespace LarpArt.Domain.Enums;

[Flags]
public enum LocationType
{
    None = 0,
    Burg = 1,
    Herberge = 2,
    Hüttendorf = 8,
    Zeltplatz = 4,
    Sonstiges = 16
}
