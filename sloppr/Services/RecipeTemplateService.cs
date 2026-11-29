namespace sloppr.Services;

using Fluid;
using Microsoft.EntityFrameworkCore;
using sloppr.DataAccess;
using sloppr.DTOs;
using sloppr.Models;

public class RecipeTemplateService : IRecipeTemplateService
{
    private const string DefaultTemplateName = "default";
    private const int MaxTemplateLength = 100_000;

    private static readonly FluidParser Parser = new();

    private readonly ApplicationDbContext _db;

    public RecipeTemplateService(ApplicationDbContext db) => _db = db;

    public async Task<IReadOnlyList<RecipeTemplate>> GetAllAsync()
    {
        return await _db.RecipeTemplates
            .AsNoTracking()
            .OrderByDescending(t => t.Name == DefaultTemplateName)
            .ThenBy(t => t.Name)
            .ToListAsync();
    }

    public async Task<RecipeTemplate?> GetByNameAsync(string name)
    {
        return await _db.RecipeTemplates.FirstOrDefaultAsync(t => t.Name == name);
    }

    public async Task<RecipeTemplate> CreateAsync(RecipeTemplateRequest request)
    {
        var name = NormalizeName(request.Name);
        ValidateTemplate(request.Content);

        if (await _db.RecipeTemplates.AnyAsync(t => t.Name == name))
        {
            throw new RecipeTemplateConflictException(
                $"A recipe template named '{name}' already exists.");
        }

        var template = new RecipeTemplate { Name = name, Content = request.Content };
        _db.RecipeTemplates.Add(template);
        await _db.SaveChangesAsync();
        return template;
    }

    public async Task<RecipeTemplate?> UpdateAsync(string name, string content)
    {
        ValidateTemplate(content);

        var template = await GetByNameAsync(NormalizeName(name));
        if (template == null)
        {
            return null;
        }

        template.Content = content;
        await _db.SaveChangesAsync();
        return template;
    }

    public async Task<bool> DeleteAsync(string name)
    {
        var template = await GetByNameAsync(NormalizeName(name));
        if (template == null)
        {
            return false;
        }

        _db.RecipeTemplates.Remove(template);
        await _db.SaveChangesAsync();
        return true;
    }

    /// <summary>Seeds the starter template when no templates exist.</summary>
    public async Task SeedDefaultAsync()
    {
        if (await _db.RecipeTemplates.AnyAsync())
        {
            return;
        }

        _db.RecipeTemplates.Add(new RecipeTemplate
        {
            Name = DefaultTemplateName,
            Content = DefaultContent.RecipeTemplate,
        });

        await _db.SaveChangesAsync();
    }

    public string GetStarterContent() => DefaultContent.RecipeTemplate;

    private static IFluidTemplate ParseOrThrow(string template)
    {
        if (!Parser.TryParse(template, out var parsed, out var error))
        {
            throw new RecipeTemplateValidationException(
                $"Template is not valid Liquid: {error}");
        }

        return parsed;
    }

    private static string NormalizeName(string name)
    {
        var trimmed = (name ?? string.Empty).Trim();

        if (trimmed.Length == 0)
        {
            throw new RecipeTemplateValidationException("Template name is required.");
        }

        if (trimmed.Length > 100)
        {
            throw new RecipeTemplateValidationException(
                "Template name must be 100 characters or fewer.");
        }

        if (trimmed.Any(c => !(char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')))
        {
            throw new RecipeTemplateValidationException(
                "Template name may only contain letters, digits, spaces, hyphens, and underscores.");
        }

        return trimmed;
    }

    private static void ValidateTemplate(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new RecipeTemplateValidationException("Template content is required.");
        }

        if (content.Length > MaxTemplateLength)
        {
            throw new RecipeTemplateValidationException(
                $"Template content must be {MaxTemplateLength} characters or fewer.");
        }

        ParseOrThrow(content);
    }
}
