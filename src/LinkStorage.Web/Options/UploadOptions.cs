namespace LinkStorage.Web.Options;

public sealed class UploadOptions
{
    public const string SectionName = "Uploads";

    public string Directory { get; set; } = "wwwroot/uploads";
    public long MaxBytes { get; set; } = 5_242_880;
    public List<string> AllowedExtensions { get; set; } = [".jpg", ".jpeg", ".png", ".gif", ".webp"];
}
