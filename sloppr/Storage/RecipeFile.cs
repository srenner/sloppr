namespace sloppr.Storage;

public class RecipeFile
{
    public string FullPath { get; init; } = string.Empty;
    public string RelativePath { get; init; } = string.Empty;
    public DateTime LastWriteTimeUtc { get; init; }
    public long Size { get; init; }
    public string Text { get; init; } = string.Empty;
}
