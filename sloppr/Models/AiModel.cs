namespace sloppr.Models;

public class AiModel : BaseModel
{
    /// <summary>Friendly name</summary>
    public required string Name { get; set; }

    /// <summary>Name the API uses (e.g. "granite4.1:8b" instead of "Granite 4.1")</summary>
    public required string Identifier { get; set; }

    public int AiProviderId { get; set; }

    public AiProvider AiProvider { get; set; }

    public int? ContextWindow { get; set; }

    /// <summary>
    /// JSON array of sloppr capability names, for example
    /// ["RecipeGeneration","OcrScanning"]. Null means the default text capabilities
    /// (all except OcrScanning); an empty array means no supported capability.
    /// </summary>
    public string? Capabilities { get; set; }
}
