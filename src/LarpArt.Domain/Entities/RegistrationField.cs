namespace LarpArt.Domain.Entities;

public class RegistrationField
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public string Label { get; set; } = string.Empty;
    // text | textarea | dropdown | radio | checkbox
    public string FieldType { get; set; } = "text";
    public string? OptionsJson { get; set; }
    public string? Placeholder { get; set; }
    public bool IsRequired { get; set; }
    public int SortOrder { get; set; }
}
