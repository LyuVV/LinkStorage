namespace LinkStorage.Web.Models;

/// <summary>Profession codes with their own independent attribute sets.</summary>
public sealed class PersonProfile
{
    public Dictionary<string, Dictionary<string, string>> Professions { get; set; } = new();
}
