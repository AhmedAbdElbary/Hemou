namespace Hemou.Infrastructure.Admin;

internal sealed class AdminFormatReadRow
{
    public string Name { get; set; } = string.Empty;
    public string[] Extensions { get; set; } = [];
    public string[] MimeTypes { get; set; } = [];
    public bool Enabled { get; set; }
    public long? MaxBytes { get; set; }
    public string? ParserName { get; set; }
}
