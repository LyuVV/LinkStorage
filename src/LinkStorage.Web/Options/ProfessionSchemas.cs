namespace LinkStorage.Web.Options;

public sealed class ProfessionSchema
{
    public string[] Required { get; set; } = [];
}

public sealed class ProfessionSchemas : Dictionary<string, ProfessionSchema>
{
    public ProfessionSchemas() : base(StringComparer.OrdinalIgnoreCase)
    {
    }
}
