using Microsoft.EntityFrameworkCore;
using sloppr.DataAccess;
using sloppr.DTOs;
using sloppr.Enums;
using sloppr.Models;

namespace sloppr.Services;

public class AiCapabilitySettingService(IServiceScopeFactory scopeFactory)
{
    private Dictionary<AiCapabilityType, AiCapabilitySetting> _settings = [];

    public IReadOnlyList<AiCapabilitySetting> GetAll()
    {
        return _settings.Values
            .OrderBy(setting => setting.Capability)
            .ToList();
    }

    public AiCapabilitySetting Get(AiCapabilityType capability)
    {
        return _settings.TryGetValue(capability, out var setting)
            ? setting
            : throw new InvalidOperationException(
                $"No settings found for capability '{capability}'.");
    }

    /// <summary>
    /// Loads the capability rows and fills any missing rows or prompts from
    /// configuration.
    /// </summary>
    public async Task Load()
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var settings = await db.AiCapabilitySettings.ToListAsync();

        foreach (var capability in Enum.GetValues<AiCapabilityType>())
        {
            var setting = settings.FirstOrDefault(s => s.Capability == capability);
            if (setting is null)
            {
                setting = new AiCapabilitySetting
                {
                    Capability = capability,
                    SystemPrompt = GetDefaults(capability).Prompt
                };
                db.AiCapabilitySettings.Add(setting);
                settings.Add(setting);
            }
            else if (string.IsNullOrWhiteSpace(setting.SystemPrompt)
                || (capability == AiCapabilityType.RecipeGeneration
                    && string.Equals(
                        setting.SystemPrompt.Trim(),
                        DefaultContent.LegacyRecipeGenerationPrompt.Trim(),
                        StringComparison.Ordinal)))
            {
                setting.SystemPrompt = GetDefaults(capability).Prompt;
            }
        }

        await db.SaveChangesAsync();
        _settings = settings.ToDictionary(setting => setting.Capability);
    }

    public async Task<IReadOnlyList<AiCapabilitySetting>> UpdateAsync(
        IReadOnlyList<AiCapabilitySettingRequest> requests)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var settings = await db.AiCapabilitySettings.ToListAsync();

        foreach (var request in requests)
        {
            var setting = settings.FirstOrDefault(s => s.Capability == request.Capability);
            if (setting is null)
            {
                setting = new AiCapabilitySetting { Capability = request.Capability };
                db.AiCapabilitySettings.Add(setting);
                settings.Add(setting);
            }

            setting.ModelId = request.ModelId;
            setting.SystemPrompt = request.SystemPrompt?.Trim() ?? string.Empty;
        }

        await db.SaveChangesAsync();
        _settings = settings.ToDictionary(setting => setting.Capability);
        return GetAll();
    }

    /// <summary>
    /// Returns the sampling temperature for a capability. Capabilities that must be
    /// faithful (extraction, OCR) use 0; generative capabilities use a low value.
    /// </summary>
    public float GetTemperature(AiCapabilityType capability)
    {
        return GetDefaults(capability).Temperature;
    }

    private static (string Prompt, float Temperature) GetDefaults(AiCapabilityType capability)
    {
        return capability switch
        {
            AiCapabilityType.IngredientExtraction =>
                (DefaultContent.IngredientExtractionPrompt, 0f),
            AiCapabilityType.IdeaGeneration =>
                (DefaultContent.IdeaGenerationPrompt, 0.8f),
            AiCapabilityType.RecipeGeneration =>
                (DefaultContent.RecipeGenerationPrompt, 0.2f),
            AiCapabilityType.OcrScanning =>
                (DefaultContent.OcrScanningPrompt, 0f),
            _ => throw new InvalidOperationException(
                $"No defaults are defined for capability '{capability}'.")
        };
    }
}
