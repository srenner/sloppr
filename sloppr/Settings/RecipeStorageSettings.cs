namespace sloppr.Settings;

public class RecipeStorageSettings
{
    /// <summary>
    /// Folder that holds recipe markdown files. Relative paths resolve from the
    /// content root; absolute paths are used as-is.
    /// </summary>
    public string Folder { get; set; } = "recipes";
}
