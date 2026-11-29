using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using sloppr.AI;
using sloppr.AI.DTOs;
using sloppr.Content;
using sloppr.DTOs;
using sloppr.Enums;
using sloppr.Models;

namespace sloppr.Services;

public class ChatService
{
    private static readonly string[] StepKeys =
    [
        "steps", "step", "instructions", "directions", "method", "procedure",
        "recipeSteps", "cookingSteps"
    ];

    private static readonly string[] InstructionKeys = ["instruction", "step", "text", "description"];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly IAiModelService _modelService;
    private readonly IChatClientFactory _factory;
    private readonly AiCapabilitySettingService _capabilitySettings;

    public ChatService(IAiModelService modelService,
                        IChatClientFactory factory,
                        AiCapabilitySettingService capabilitySettings)
    {
        _modelService = modelService;
        _factory = factory;
        _capabilitySettings = capabilitySettings;
    }

    private static ChatClientConfig CreateConfig(AiModel model) => new()
    {
        ProviderType = model.AiProvider.ProviderType,
        ModelName = model.Identifier,
        Endpoint = model.AiProvider.BaseUrl,
        ApiKey = null // todo
    };

    private static string RecipePrompt(string prompt) =>
        $"{prompt.TrimEnd()}\n\nEvery ingredient must have a non-empty name. Return ingredients and at least one step. Do not include description or notes.";

    private async Task<AiModel?> ResolveModelAsync(AiCapabilityType capability)
    {
        var setting = _capabilitySettings.Get(capability);
        if (setting.ModelId is int modelId)
        {
            var preferred = await _modelService.GetByIdWithProviderAsync(modelId);
            if (preferred is not null)
            {
                return preferred;
            }
        }

        return await _modelService.GetForCapabilityAsync(capability);
    }

    public async Task<(string[] Ingredients, string[] Cuisines)> ExtractIngredientsAndCuisines(string prompt)
    {
        var capability = _capabilitySettings.Get(AiCapabilityType.IngredientExtraction);
        var model = await ResolveModelAsync(AiCapabilityType.IngredientExtraction);
        if (model is null)
        {
            return ([], []);
        }

        var extracted = await ExtractResponse<ExtractedIngredientsAndCuisinesResponse>(
            capability.SystemPrompt,
            prompt,
            model,
            _capabilitySettings.GetTemperature(AiCapabilityType.IngredientExtraction));

        return extracted is null
            ? ([], [])
            : (extracted.Ingredients.ToArray(), extracted.Cuisines.ToArray());
    }

    private async Task<TResponse?> ExtractResponse<TResponse>(string systemPrompt,
                                                              string userPrompt,
                                                              AiModel model,
                                                              float temperature)
        where TResponse : class
    {
        var config = CreateConfig(model);

        IChatClient client = _factory.Create(config);
        List<ChatMessage> messages = new()
        {
            new ChatMessage(ChatRole.System, systemPrompt),
                new ChatMessage(ChatRole.User, userPrompt),
        };

        ChatResponse response = await client.GetResponseAsync(messages, new ChatOptions
        {
            Temperature = temperature,
            ResponseFormat = ChatResponseFormat.ForJsonSchema<TResponse>(JsonOptions)
        });

        return JsonSerializer.Deserialize<TResponse>(response.Text, JsonOptions);
    }

    public async Task<string[]> GenerateIdeas(string userPrompt, string[] keyIngredients, string[] cuisines)
    {
        var capability = _capabilitySettings.Get(AiCapabilityType.IdeaGeneration);
        var model = await ResolveModelAsync(AiCapabilityType.IdeaGeneration);
        if (model is null)
        {
            return [];
        }

        var config = CreateConfig(model);

        IChatClient client = _factory.Create(config);

        StringBuilder refinedPrompt = new StringBuilder("Plan a meal");
        if (keyIngredients.Length > 0)
        {
            refinedPrompt.Append(" based on the following ingredients: ");
            refinedPrompt.Append(String.Join(", ", keyIngredients));

        }
        if (cuisines.Length > 0)
        {
            refinedPrompt.Append(". User has cuisine preference: ");
            refinedPrompt.Append(string.Join(", ", cuisines) + ".");
        }
        if (userPrompt.Length > 0)
        {
            refinedPrompt.Append(" Input from user: ");
            refinedPrompt.Append(userPrompt);
        }

        List<ChatMessage> messages = new()
            {
                new ChatMessage(ChatRole.System, capability.SystemPrompt),
                new ChatMessage(ChatRole.User, refinedPrompt.ToString()),
            };
        ChatResponse response = await client.GetResponseAsync(messages, new ChatOptions
        {
            Temperature = _capabilitySettings.GetTemperature(AiCapabilityType.IdeaGeneration),
            ResponseFormat = ChatResponseFormat.ForJsonSchema<GeneratedIdeasResponse>(JsonOptions)
        });

        var generated = JsonSerializer.Deserialize<GeneratedIdeasResponse>(response.Text, JsonOptions);
        return generated is null ? [] : generated.Ideas.ToArray();
    }

    public async Task<RecipeContent?> GenerateRecipeAsync(MealIdea idea)
    {
        var capability = _capabilitySettings.Get(AiCapabilityType.RecipeGeneration);
        var model = await ResolveModelAsync(AiCapabilityType.RecipeGeneration);
        if (model is null)
        {
            return null;
        }

        var config = CreateConfig(model);

        var keyIngredients = string.Join(", ", idea.KeyIngredients.Select(k => k.Name));
        var userPrompt = $"Meal idea: {idea.Name}\n"
            + $"Key ingredients: {keyIngredients}";

        List<ChatMessage> messages = new()
        {
            new ChatMessage(ChatRole.System, RecipePrompt(capability.SystemPrompt)),
            new ChatMessage(ChatRole.User, userPrompt),
        };

        try
        {
            IChatClient client = _factory.Create(config);
            ChatResponse response = await client.GetResponseAsync(
                messages, new ChatOptions
                {
                    Temperature = _capabilitySettings.GetTemperature(AiCapabilityType.RecipeGeneration),
                    ResponseFormat = ChatResponseFormat.ForJsonSchema<RecipeGenerationContent>(
                        JsonOptions, "recipe", "A complete recipe")
                });

            return ParseRecipeContent(response.Text).Content;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Starts streaming the recipe for a meal idea. Returns null when the recipe model
    /// is not configured or cannot be resolved.
    /// </summary>
    public async Task<IAsyncEnumerable<string>?> StreamRecipeAsync(
        MealIdea idea, CancellationToken cancellationToken)
    {
        var capability = _capabilitySettings.Get(AiCapabilityType.RecipeGeneration);
        var model = await ResolveModelAsync(AiCapabilityType.RecipeGeneration);
        if (model is null)
        {
            return null;
        }

        var config = CreateConfig(model);

        var keyIngredients = string.Join(", ", idea.KeyIngredients.Select(k => k.Name));
        var userPrompt = $"Meal idea: {idea.Name}\n"
            + $"Key ingredients: {keyIngredients}";

        List<ChatMessage> messages = new()
        {
            new ChatMessage(ChatRole.System, RecipePrompt(capability.SystemPrompt)),
            new ChatMessage(ChatRole.User, userPrompt),
        };

        try
        {
            IChatClient client = _factory.Create(config);
            return StreamDeltas(
                client,
                messages,
                _capabilitySettings.GetTemperature(AiCapabilityType.RecipeGeneration),
                cancellationToken);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static async IAsyncEnumerable<string> StreamDeltas(
        IChatClient client,
        List<ChatMessage> messages,
        float temperature,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var options = new ChatOptions
        {
            Temperature = temperature,
            ResponseFormat = ChatResponseFormat.ForJsonSchema<RecipeGenerationContent>(
                JsonOptions, "recipe", "A complete recipe")
        };

        await foreach (var update in client.GetStreamingResponseAsync(
            messages, options, cancellationToken))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                yield return update.Text;
            }
        }
    }

    /// <summary>
    /// Parses the accumulated streaming JSON into a recipe entity. Returns a null recipe
    /// and a short reason when the model output is not a valid recipe.
    /// </summary>
    public (RecipeContent? Content, string? Error) ParseRecipeContent(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return (null, "The response was empty.");
        }

        RecipeContent? generated;
        try
        {
            // Read a single JSON value so leading or trailing prose and code fences do
            // not invalidate an otherwise complete recipe object.
            var start = json.IndexOf('{');
            if (start < 0)
            {
                return (FallbackRecipe(json), null);
            }

            var reader = new Utf8JsonReader(
                Encoding.UTF8.GetBytes(json[start..]),
                new JsonReaderOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip
                });

            if (!reader.Read())
            {
                return (null, "The response was not valid JSON.");
            }

            using var document = JsonDocument.ParseValue(ref reader);
            generated = NormalizeRecipe(
                document.RootElement,
                document.Deserialize<RecipeGenerationContent>(JsonOptions));
        }
        catch (JsonException)
        {
            return (FallbackRecipe(json), null);
        }

        if (generated == null)
        {
            return (FallbackRecipe(json), null);
        }

        return (generated, null);
    }

    private static RecipeContent FallbackRecipe(string text)
    {
        var firstLine = text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(line =>
                !line.StartsWith('{')
                && !line.StartsWith('[')
                && !line.StartsWith("```"));

        var name = firstLine?.TrimStart('#', '*', '-', ' ').Trim();

        var content = new RecipeContent
        {
            Name = string.IsNullOrWhiteSpace(name) ? "Untitled Recipe" : name,
            Notes = text.Trim()
        };
        content.Normalize();
        return content;
    }

    private static RecipeContent? NormalizeRecipe(JsonElement root, RecipeGenerationContent? generated)
    {
        if (generated is null)
        {
            return null;
        }

        if (generated.Steps is not { Count: > 0 })
        {
            generated.Steps = ReadSteps(root);
        }

        var content = generated.ToContent();
        content.Normalize();
        return content;
    }

    private static List<RecipeStepContent> ReadSteps(JsonElement root)
    {
        foreach (var key in StepKeys)
        {
            if (!TryGetProperty(root, key, out var value) || value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var steps = new List<RecipeStepContent>();
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var instruction = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(instruction))
                    {
                        steps.Add(new RecipeStepContent { Instruction = instruction });
                    }
                }
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    var step = item.Deserialize<RecipeStepContent>(JsonOptions);
                    if (step is not null)
                    {
                        if (string.IsNullOrWhiteSpace(step.Instruction))
                        {
                            foreach (var instructionKey in InstructionKeys)
                            {
                                if (TryGetProperty(item, instructionKey, out var raw)
                                    && raw.ValueKind == JsonValueKind.String)
                                {
                                    step.Instruction = raw.GetString() ?? string.Empty;
                                    break;
                                }
                            }
                        }

                        steps.Add(step);
                    }
                }
            }

            if (steps.Count > 0)
            {
                return steps;
            }
        }

        return [];
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            value = default;
            return false;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    public async Task<RecipeContent?> GenerateRecipeFromImageAsync(byte[] imageBytes, string contentType)
    {
        var ocrCapability = _capabilitySettings.Get(AiCapabilityType.OcrScanning);
        var ocrModel = await ResolveModelAsync(AiCapabilityType.OcrScanning);
        if (ocrModel is null)
        {
            return null;
        }

        var ocrConfig = CreateConfig(ocrModel);

        var ocrMessage = new ChatMessage(
            ChatRole.User,
            "Transcribe every visible character in this image exactly.");
        ocrMessage.Contents.Add(new DataContent(imageBytes, contentType));

        List<ChatMessage> ocrMessages = new()
        {
            new ChatMessage(ChatRole.System, ocrCapability.SystemPrompt),
            ocrMessage,
        };

        string? extractedText;
        try
        {
            IChatClient ocrClient = _factory.Create(ocrConfig);
            ChatResponse ocrResponse = await ocrClient.GetResponseAsync(
                ocrMessages,
                new ChatOptions
                {
                    Temperature = _capabilitySettings.GetTemperature(AiCapabilityType.OcrScanning)
                });
            extractedText = ocrResponse.Text?.Trim();
        }
        catch (Exception)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(extractedText))
        {
            return null;
        }

        var recipeCapability = _capabilitySettings.Get(AiCapabilityType.RecipeGeneration);
        var recipeModel = await ResolveModelAsync(AiCapabilityType.RecipeGeneration);
        if (recipeModel is null)
        {
            return null;
        }

        var recipeConfig = CreateConfig(recipeModel);

        List<ChatMessage> recipeMessages = new()
        {
            new ChatMessage(ChatRole.System, RecipePrompt(recipeCapability.SystemPrompt)),
            new ChatMessage(ChatRole.User, extractedText),
        };

        try
        {
            IChatClient recipeClient = _factory.Create(recipeConfig);
            ChatResponse response = await recipeClient.GetResponseAsync(
                recipeMessages, new ChatOptions
                {
                    Temperature = _capabilitySettings.GetTemperature(AiCapabilityType.RecipeGeneration),
                    ResponseFormat = ChatResponseFormat.ForJsonSchema<RecipeGenerationContent>(
                        JsonOptions, "recipe", "A complete recipe")
                });

            return ParseRecipeContent(response.Text).Content;
        }
        catch (Exception)
        {
            return null;
        }
    }
}


