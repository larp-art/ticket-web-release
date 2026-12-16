namespace LarpArt.Domain.Entities;

public class CharacterTypeOption
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool ShowInTickets { get; set; } = true;
    public bool RequiresApplication { get; set; } = false;
    public int SortOrder { get; set; } = 0;
}
