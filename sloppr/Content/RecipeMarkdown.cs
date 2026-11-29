using System.Globalization;
using System.Text;
using sloppr.Enums;

namespace sloppr.Content;

/// <summary>
/// Reads and writes the recipe markdown format: flat frontmatter for index
/// metadata and a freeform body that owns the title, description, ingredients,
/// steps, and notes.
/// </summary>
public static class RecipeMarkdown
{
    public const int MaxFileBytes = 1024 * 1024;

    private const string FrontmatterFence = "---";

    public static RecipeDocument Parse(string markdown)
    {
        var document = new RecipeDocument();
        var text = (markdown ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = text.Split('\n');

        var bodyStart = 0;
        if (lines.Length > 0 && lines[0].Trim() == FrontmatterFence)
        {
            var close = -1;
            for (var i = 1; i < lines.Length; i++)
            {
                if (lines[i].Trim() == FrontmatterFence)
                {
                    close = i;
                    break;
                }
            }

            if (close > 0)
            {
                ApplyFrontmatter(document, ReadFrontmatter(lines, 1, close));
                bodyStart = close + 1;
            }
        }

        document.Body = string.Join('\n', lines.Skip(bodyStart)).Trim();
        document.Name = ExtractTitle(document.Body);
        document.Description = ExtractDescription(document.Body);
        return document;
    }

    public static string Serialize(RecipeDocument document)
    {
        var builder = new StringBuilder();
        builder.Append(FrontmatterFence).Append('\n');
        builder.Append("servings: ").Append(FormatNumber(document.ServingCount)).Append('\n');
        builder.Append("prepMinutes: ").Append(FormatNumber(document.PrepTimeMinutes)).Append('\n');
        builder.Append("cookMinutes: ").Append(FormatNumber(document.CookTimeMinutes)).Append('\n');

        if (document.Difficulty.HasValue)
        {
            builder.Append("difficulty: ").Append(FormatNumber(document.Difficulty.Value)).Append('\n');
        }

        builder.Append("source: ").Append(document.SourceType).Append('\n');

        if (document.MealIdeaId.HasValue)
        {
            builder.Append("mealIdeaId: ").Append(FormatNumber(document.MealIdeaId.Value)).Append('\n');
        }

        if (!string.IsNullOrWhiteSpace(document.Uid))
        {
            builder.Append("uid: ").Append(document.Uid.Trim()).Append('\n');
        }

        if (document.CreatedAt.HasValue)
        {
            builder.Append("createdAt: ")
                .Append(FormatDate(document.CreatedAt.Value))
                .Append('\n');
        }

        if (document.UpdatedAt.HasValue)
        {
            builder.Append("updatedAt: ")
                .Append(FormatDate(document.UpdatedAt.Value))
                .Append('\n');
        }

        builder.Append(FrontmatterFence).Append('\n').Append('\n');
        builder.Append(document.Body.Trim());
        builder.Append('\n');
        return builder.ToString();
    }

    public static RecipeDocument FromContent(
        RecipeContent content,
        RecipeSourceType sourceType,
        int? mealIdeaId,
        string uid,
        DateTime createdAt,
        DateTime updatedAt)
    {
        content.Normalize();

        return new RecipeDocument
        {
            Name = content.Name,
            Description = content.Description,
            ServingCount = content.ServingCount,
            PrepTimeMinutes = content.PrepTimeMinutes,
            CookTimeMinutes = content.CookTimeMinutes,
            Difficulty = content.Difficulty,
            SourceType = sourceType,
            MealIdeaId = mealIdeaId,
            Uid = uid,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
            Body = RenderBody(content)
        };
    }

    /// <summary>Renders the canonical recipe body for a stored file or cookbook snapshot.</summary>
    public static string RenderBody(RecipeContent content)
    {
        content.Normalize();
        var builder = new StringBuilder();

        if (!string.IsNullOrWhiteSpace(content.Name))
        {
            builder.Append("# ").Append(content.Name).Append("\n\n");
        }

        if (!string.IsNullOrWhiteSpace(content.Description))
        {
            builder.Append(content.Description).Append("\n\n");
        }

        if (content.Ingredients.Count > 0)
        {
            builder.Append("## Ingredients\n\n");
            AppendIngredients(builder, content.Ingredients);
            builder.Append('\n');
        }

        if (content.Steps.Count > 0)
        {
            builder.Append("## Steps\n\n");
            AppendSteps(builder, content.Steps);
            builder.Append('\n');
        }

        if (!string.IsNullOrWhiteSpace(content.Notes))
        {
            builder.Append("## Notes\n\n").Append(content.Notes.Trim()).Append('\n');
        }

        return builder.ToString().TrimEnd() + "\n";
    }

    private static Dictionary<string, string> ReadFrontmatter(string[] lines, int start, int end)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (var i = start; i < end; i++)
        {
            var line = lines[i];
            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var key = line[..colon].Trim();
            if (key.Length == 0)
            {
                continue;
            }

            values[key] = Unquote(line[(colon + 1)..].Trim());
        }

        return values;
    }

    private static void ApplyFrontmatter(
        RecipeDocument document,
        Dictionary<string, string> values)
    {
        if (TryInt(values, "servings", out var servings))
        {
            document.ServingCount = Math.Clamp(servings, 1, 100);
        }

        if (TryInt(values, "prepMinutes", out var prep) || TryInt(values, "prep", out prep))
        {
            document.PrepTimeMinutes = Math.Max(0, prep);
        }

        if (TryInt(values, "cookMinutes", out var cook) || TryInt(values, "cook", out cook))
        {
            document.CookTimeMinutes = Math.Max(0, cook);
        }

        if (TryInt(values, "difficulty", out var difficulty))
        {
            document.Difficulty = Math.Clamp(difficulty, 1, 3);
        }

        if (TryValue(values, "source", out var source)
            && Enum.TryParse<RecipeSourceType>(source, true, out var sourceType))
        {
            document.SourceType = sourceType;
        }

        if (TryInt(values, "mealIdeaId", out var mealIdeaId))
        {
            document.MealIdeaId = mealIdeaId;
        }

        if (TryValue(values, "uid", out var uid))
        {
            document.Uid = uid;
        }

        if (TryDate(values, "createdAt", out var createdAt)
            || TryDate(values, "created", out createdAt))
        {
            document.CreatedAt = createdAt;
        }

        if (TryDate(values, "updatedAt", out var updatedAt)
            || TryDate(values, "updated", out updatedAt))
        {
            document.UpdatedAt = updatedAt;
        }
    }

    private static string ExtractTitle(string body)
    {
        foreach (var line in body.Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                return trimmed[2..].Trim();
            }
        }

        return string.Empty;
    }

    private static string ExtractDescription(string body)
    {
        var lines = body.Split('\n');
        var sawTitle = false;
        var paragraph = new List<string>();

        foreach (var line in lines)
        {
            var trimmed = line.Trim();

            if (!sawTitle)
            {
                if (trimmed.StartsWith("# ", StringComparison.Ordinal))
                {
                    sawTitle = true;
                }

                continue;
            }

            if (trimmed.Length == 0)
            {
                if (paragraph.Count > 0)
                {
                    break;
                }

                continue;
            }

            if (trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                break;
            }

            if (trimmed.StartsWith("- ", StringComparison.Ordinal)
                || trimmed.StartsWith("* ", StringComparison.Ordinal))
            {
                if (paragraph.Count > 0)
                {
                    break;
                }

                continue;
            }

            paragraph.Add(trimmed);
        }

        return paragraph.Count == 0 ? string.Empty : string.Join(' ', paragraph);
    }

    private static void AppendIngredients(
        StringBuilder builder,
        IReadOnlyList<RecipeIngredientContent> ingredients)
    {
        foreach (var ingredient in ingredients)
        {
            builder.Append("- ");

            if (ingredient.Quantity.HasValue)
            {
                builder.Append(FormatNumber(ingredient.Quantity.Value)).Append(' ');
            }

            if (!string.IsNullOrWhiteSpace(ingredient.Unit))
            {
                builder.Append(ingredient.Unit.Trim()).Append(' ');
            }

            builder.Append(ingredient.Name.Trim());

            if (!string.IsNullOrWhiteSpace(ingredient.Note))
            {
                builder.Append(" — ").Append(ingredient.Note.Trim());
            }

            builder.Append('\n');
        }
    }

    private static void AppendSteps(
        StringBuilder builder,
        IReadOnlyList<RecipeStepContent> steps)
    {
        string? currentGroup = null;

        foreach (var step in steps)
        {
            if (string.IsNullOrWhiteSpace(step.Instruction))
            {
                continue;
            }

            builder.Append("1. ");

            var group = step.Group?.Trim();
            if (!string.IsNullOrWhiteSpace(group)
                && !string.Equals(group, currentGroup, StringComparison.OrdinalIgnoreCase))
            {
                builder.Append("**").Append(group).Append(":** ");
                currentGroup = group;
            }

            builder.Append(step.Instruction.Trim()).Append('\n');
        }
    }

    private static bool TryValue(
        Dictionary<string, string> values,
        string key,
        out string value)
    {
        if (values.TryGetValue(key, out var raw)
            && !string.IsNullOrWhiteSpace(raw)
            && !string.Equals(raw, "null", StringComparison.OrdinalIgnoreCase)
            && raw != "~")
        {
            value = raw;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryInt(
        Dictionary<string, string> values,
        string key,
        out int value)
    {
        if (TryValue(values, key, out var raw)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryDate(
        Dictionary<string, string> values,
        string key,
        out DateTime value)
    {
        if (TryValue(values, key, out var raw)
            && DateTime.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2
            && ((value[0] == '"' && value[^1] == '"')
                || (value[0] == '\'' && value[^1] == '\'')))
        {
            return value[1..^1];
        }

        return value;
    }

    private static string FormatNumber(double value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string FormatDate(DateTime value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
