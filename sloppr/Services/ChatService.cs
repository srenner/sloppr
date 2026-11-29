using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using sloppr.AI;
using sloppr.AI.DTOs;
using sloppr.Content;
using sloppr.DTOs;
using sloppr.Enums;
using sloppr.Mappers;
using sloppr.Models;
using sloppr.Settings;

namespace sloppr.Services;

public class ChatService
{
    private readonly ProviderTypeSettings _providerTypeSettings;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly IAiModelService _modelService;
    private readonly IChatClientFactory _factory;
    private readonly AiCapabilitySettingService _capabilitySettings;
    private readonly RecipeMapper _recipeMapper;

    public ChatService(IOptions<ProviderTypeSettings> options,
                        IAiModelService modelService,
                        IChatClientFactory factory,
                        AiCapabilitySettingService capabilitySettings,
                        RecipeMapper recipeMapper)
    {
        _providerTypeSettings = options.Value; // unwrap the actual settings object
        _modelService = modelService;
        _factory = factory;
        _capabilitySettings = capabilitySettings;
        _recipeMapper = recipeMapper;
    }

    public string GetChatPath(AiProviderType type)
    {
        return _providerTypeSettings.Types[type].ChatPath;
    }

    public async Task<(string[] Ingredients, string[] Cuisines)> ExtractIngredientsAndCuisines(string prompt)
    {
        var capability = _capabilitySettings.Get(AiCapabilityType.IngredientExtraction);
        if (capability.ModelId is not int modelId)
        {
            return ([], []);
        }

        var model = await _modelService.GetByIdWithProviderAsync(modelId);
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
        var config = new ChatClientConfig
        {
            ProviderType = model.AiProvider.ProviderType,
            ModelName = model.Identifier,
            Endpoint = model.AiProvider.BaseUrl,
            ApiKey = null // todo,
        };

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
        if (capability.ModelId is not int modelId)
        {
            return [];
        }

        var model = await _modelService.GetByIdWithProviderAsync(modelId);
        if (model is null)
        {
            return [];
        }

        var config = new ChatClientConfig
        {
            ProviderType = model.AiProvider.ProviderType,
            ModelName = model.Identifier,
            Endpoint = model.AiProvider.BaseUrl,
            ApiKey = null // todo
        };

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

    public async Task<Recipe?> GenerateRecipeAsync(MealIdea idea)
    {
        var capability = _capabilitySettings.Get(AiCapabilityType.RecipeGeneration);
        if (!capability.ModelId.HasValue)
        {
            return null;
        }
        int recipeModelId = capability.ModelId.Value;

        var model = await _modelService.GetByIdWithProviderAsync(recipeModelId);
        if (model == null)
        {
            return null;
        }

        var config = new ChatClientConfig
        {
            ProviderType = model.AiProvider.ProviderType,
            ModelName = model.Identifier,
            Endpoint = model.AiProvider.BaseUrl,
            ApiKey = null // todo
        };

        var keyIngredients = string.Join(", ", idea.KeyIngredients.Select(k => k.Name));
        var userPrompt = $"Meal idea: {idea.Name}\n"
            + $"Key ingredients: {keyIngredients}";

        List<ChatMessage> messages = new()
        {
            new ChatMessage(ChatRole.System, capability.SystemPrompt),
            new ChatMessage(ChatRole.User, userPrompt),
        };

        try
        {
            IChatClient client = _factory.Create(config);
            ChatResponse response = await client.GetResponseAsync(
                messages, new ChatOptions
                {
                    Temperature = _capabilitySettings.GetTemperature(AiCapabilityType.RecipeGeneration),
                    ResponseFormat = ChatResponseFormat.ForJsonSchema<RecipeContent>(
                        JsonOptions, "recipe", "A complete recipe")
                });

            return ParseRecipeContent(response.Text).Recipe;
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
        if (capability.ModelId is not int recipeModelId)
        {
            return null;
        }

        var model = await _modelService.GetByIdWithProviderAsync(recipeModelId);
        if (model == null)
        {
            return null;
        }

        var config = new ChatClientConfig
        {
            ProviderType = model.AiProvider.ProviderType,
            ModelName = model.Identifier,
            Endpoint = model.AiProvider.BaseUrl,
            ApiKey = null // todo
        };

        var keyIngredients = string.Join(", ", idea.KeyIngredients.Select(k => k.Name));
        var userPrompt = $"Meal idea: {idea.Name}\n"
            + $"Key ingredients: {keyIngredients}";

        List<ChatMessage> messages = new()
        {
            new ChatMessage(ChatRole.System, capability.SystemPrompt),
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
            ResponseFormat = ChatResponseFormat.ForJsonSchema<RecipeContent>(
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
    public (Recipe? Recipe, string? Error) ParseRecipeContent(string? json)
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
                return (null, "The response did not contain a recipe object.");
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
            generated = document.Deserialize<RecipeContent>(JsonOptions);
        }
        catch (JsonException exception)
        {
            return (null, $"The response was not valid JSON ({exception.Message})");
        }

        if (generated == null)
        {
            return (null, "The response was not valid JSON.");
        }

        generated.Steps = NormalizeSteps(generated.Steps);
        ConstrainGeneratedContent(generated);

        var errors = RecipeContentJson.Validate(generated);
        if (errors.Count > 0)
        {
            return (null, errors[0]);
        }

        if (generated.Steps.Count == 0)
        {
            return (null, "The response had no cooking steps.");
        }

        if (generated.Ingredients.Any(IsInstructionText))
        {
            return (null, "An ingredient looked like an instruction.");
        }

        return (_recipeMapper.ToEntity(generated), null);
    }

    /// <summary>
    /// Keeps model output inside the bounds the save endpoint enforces so a recipe that
    /// was streamed and accepted can always be persisted.
    /// </summary>
    private static void ConstrainGeneratedContent(RecipeContent content)
    {
        // Models use notes for serving suggestions and marketing copy rather than
        // recipe information. Generated recipes keep the field empty.
        content.Notes = null;

        if (content.ServingCount < 1 || content.ServingCount > 100)
        {
            content.ServingCount = 4;
        }

        content.PrepTimeMinutes = Math.Clamp(content.PrepTimeMinutes, 0, 1440);
        content.CookTimeMinutes = Math.Clamp(content.CookTimeMinutes, 0, 1440);

        if (content.Difficulty is not (>= 1 and <= 3))
        {
            content.Difficulty = null;
        }

        content.Ingredients ??= [];

        foreach (var ingredient in content.Ingredients)
        {
            if (!string.IsNullOrWhiteSpace(ingredient.Name))
            {
                continue;
            }

            // Some models put the whole ingredient line in note and leave name blank,
            // which the save endpoint rejects with "Ingredient name is required."
            if (!string.IsNullOrWhiteSpace(ingredient.Note))
            {
                ingredient.Name = ingredient.Note.Trim();
                ingredient.Note = null;
            }
        }

        content.Ingredients.RemoveAll(
            ingredient => string.IsNullOrWhiteSpace(ingredient.Name));
    }

    /// <summary>
    /// Rejects ingredient names that are really instructions or descriptions. Small
    /// models sometimes emit sentences such as "Combine with flour for coating."
    /// instead of a food item, which renders as a plausible-looking but useless
    /// ingredient.
    /// </summary>
    private static bool IsInstructionText(RecipeIngredientContent ingredient)
    {
        var name = ingredient.Name.Trim();
        return name.EndsWith('.')
            || name.Contains(" until ", StringComparison.OrdinalIgnoreCase)
            || name.Contains(" then ", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<Recipe?> GenerateRecipeFromImageAsync(byte[] imageBytes, string contentType)
    {
        var ocrCapability = _capabilitySettings.Get(AiCapabilityType.OcrScanning);
        if (ocrCapability.ModelId is not int ocrModelId)
        {
            return null;
        }

        var ocrModel = await _modelService.GetByIdWithProviderAsync(ocrModelId);
        if (ocrModel is null)
        {
            return null;
        }

        var ocrConfig = new ChatClientConfig
        {
            ProviderType = ocrModel.AiProvider.ProviderType,
            ModelName = ocrModel.Identifier,
            Endpoint = ocrModel.AiProvider.BaseUrl,
            ApiKey = null // todo
        };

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
        if (recipeCapability.ModelId is not int recipeModelId)
        {
            return null;
        }

        var recipeModel = await _modelService.GetByIdWithProviderAsync(recipeModelId);
        if (recipeModel is null)
        {
            return null;
        }

        var recipeConfig = new ChatClientConfig
        {
            ProviderType = recipeModel.AiProvider.ProviderType,
            ModelName = recipeModel.Identifier,
            Endpoint = recipeModel.AiProvider.BaseUrl,
            ApiKey = null // todo
        };

        List<ChatMessage> recipeMessages = new()
        {
            new ChatMessage(ChatRole.System, recipeCapability.SystemPrompt),
            new ChatMessage(
                ChatRole.User,
                "Build one complete recipe from this transcribed recipe text. " +
                "Parse each ingredient line into exactly one ingredient object with name, " +
                "quantity, unit, group, and note. Every ingredient must have a non-empty name. " +
                "Never split one ingredient line across multiple ingredients and never put the " +
                "whole ingredient line in note. " +
                "Use group only for an explicit component heading in the source, such as Sauce, " +
                "Marinade, Filling, or Topping. Never use food categories or table columns " +
                "(for example Vegetables, Fruit, Protein, Meat, Dairy, or Pantry) as a group. " +
                "Leave group empty when the source does not name a component. " +
                $"Return the JSON recipe.\n\n{extractedText}"),
        };

        try
        {
            IChatClient recipeClient = _factory.Create(recipeConfig);
            ChatResponse response = await recipeClient.GetResponseAsync(
                recipeMessages, new ChatOptions
                {
                    Temperature = _capabilitySettings.GetTemperature(AiCapabilityType.RecipeGeneration),
                    ResponseFormat = ChatResponseFormat.ForJsonSchema<RecipeContent>(
                        JsonOptions, "recipe", "A complete recipe")
                });

            var generated = JsonSerializer.Deserialize<RecipeContent>(
                response.Text, JsonOptions);
            if (generated == null)
            {
                return null;
            }

            generated.Steps = NormalizeSteps(generated.Steps);

            if (RecipeContentJson.Validate(generated).Count > 0)
            {
                return null;
            }

            var recipe = _recipeMapper.ToEntity(generated);
            recipe.SourceType = RecipeSourceType.Import;
            return recipe;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Some models emit a step whose only content is a section label. Treat that as
    /// the group for the steps that follow and drop the empty step so the rendered
    /// recipe does not contain blank numbered entries.
    /// </summary>
    private static List<RecipeStepContent> NormalizeSteps(List<RecipeStepContent>? steps)
    {
        var normalized = new List<RecipeStepContent>();
        string? group = null;

        foreach (var step in steps ?? [])
        {
            if (string.IsNullOrWhiteSpace(step.Instruction))
            {
                if (!string.IsNullOrWhiteSpace(step.Group))
                {
                    group = step.Group.Trim();
                }
                continue;
            }

            step.Instruction = step.Instruction.Trim();
            step.Group = string.IsNullOrWhiteSpace(step.Group) ? group : step.Group.Trim();
            normalized.Add(step);
        }

        return normalized;
    }
}


