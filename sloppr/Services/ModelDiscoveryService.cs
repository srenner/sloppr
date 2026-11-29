using System.Text.Json;
using sloppr.AI.ModelDiscoveryResponse;
using sloppr.Enums;
using sloppr.Models;

namespace sloppr.Services;

public class ModelDiscoveryService : IModelDiscoveryService
{
    private static readonly AiCapabilityType[] TextCapabilities =
    [
        AiCapabilityType.IngredientExtraction,
        AiCapabilityType.IdeaGeneration,
        AiCapabilityType.RecipeGeneration
    ];

    public List<AiModel> Parse(AiProvider provider, string response)
    {

        var discoveredModels =
        provider.ProviderType switch
        {
            AiProviderType.Ollama => ParseOllama(provider.Id, response),
            AiProviderType.OpenAI => ParseOpenAI(provider.Id, response),
            _ => throw new NotSupportedException($"Unknown provider type: '{provider.ProviderType}'.")
        };

        var existingModelIdentifiers = provider.ProviderModels.Select(m => m.Identifier).ToHashSet();
        return discoveredModels.Where(model => !existingModelIdentifiers.Contains(model.Identifier)).ToList();
    }

    private static List<AiModel> ParseOllama(int providerId, string response)
    {
        var models = new List<AiModel>();
        var ollamaResponse = JsonSerializer.Deserialize<OllamaModelDiscoveryResponse>(response);

        if (ollamaResponse?.Data?.Count > 0)
        {
            foreach (var model in ollamaResponse.Data)
            {
                models.Add(new AiModel
                {
                    Identifier = model.Id,
                    Name = model.Id,
                    AiProvider = new(),
                    AiProviderId = providerId,
                    IsActive = false
                });
            }
        }
        return models;
    }

    private static List<AiModel> ParseOpenAI(int providerId, string response)
    {
        throw new NotImplementedException();
    }

    public string? ParseCapabilities(string response)
    {
        try
        {
            using var document = JsonDocument.Parse(response);
            if (!document.RootElement.TryGetProperty("capabilities", out var capabilities)
                || capabilities.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var values = capabilities.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .SelectMany(value => MapCapabilities(value!))
                .Distinct()
                .Select(capability => capability.ToString())
                .ToList();

            return JsonSerializer.Serialize(values);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static AiCapabilityType[] MapCapabilities(string capability) =>
        capability.ToLowerInvariant() switch
        {
            "completion" => TextCapabilities,
            "vision" => [AiCapabilityType.OcrScanning],
            _ => []
        };
}
