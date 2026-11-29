using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using sloppr.DTOs;
using sloppr.Mappers;
using sloppr.Services;

namespace sloppr.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class AiInferenceController(ChatService chatService,
                                       IKeyIngredientService keyIngredientService,
                                       ICuisineService cuisineService,
                                       IMealIdeaService mealIdeaService,
                                       MealIdeaMapper mealIdeaMapper) : ControllerBase
    {
        private const int MaxImageBytes = 10 * 1024 * 1024;

        private static readonly JsonSerializerOptions StreamJsonOptions = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        /// <summary>
        /// Take initial user prompt, upsert extracted ingredients and cuisines, and generate meal ideas.
        /// </summary>
        [HttpPost("meal-ideas")]
        public async Task<ActionResult<IEnumerable<MealIdeaDTO>>> GenerateMealIdeasAsync([FromBody] MealIdeasRequest request)
        {
            var (ingredients, cuisines) = await chatService.ExtractIngredientsAndCuisines(request.Prompt);
            var keyIngredients = await keyIngredientService.Upsert(ingredients);

            await cuisineService.Upsert(cuisines);

            var ideas = await chatService.GenerateIdeas(request.Prompt, ingredients, cuisines);

            var mealIdeas = await mealIdeaService.CreateRangeAsync(ideas, keyIngredients.Select(k => k.Id));

            return Ok(mealIdeas.Select(mealIdeaMapper.ToDto).ToList());
        }

        /// <summary>
        /// LLM call to preview a Recipe based on a Meal Idea. The preview is not persisted;
        /// save it with POST /api/Recipes when the user accepts it.
        /// </summary>
        [HttpPost("recipes/{mealIdeaId:int}")]
        public async Task<ActionResult<RecipeDTO>> GenerateRecipeAsync(int mealIdeaId)
        {
            var mealIdea = await mealIdeaService.GetByIdWithIngredientsAsync(mealIdeaId);
            if (mealIdea == null)
            {
                return NotFound();
            }

            var content = await chatService.GenerateRecipeAsync(mealIdea);
            if (content == null)
            {
                return StatusCode(StatusCodes.Status502BadGateway,
                    new[] { "The recipe model is unavailable or returned an invalid response." });
            }

            return Ok(new RecipeDTO { Content = content });
        }

        /// <summary>
        /// Streams a Recipe preview for a Meal Idea as JSON fragments, followed by a
        /// <c>done</c> event containing the same payload as POST /api/AiInference/recipes/{id}.
        /// Nothing is persisted.
        /// </summary>
        [HttpPost("recipes/{mealIdeaId:int}/stream")]
        [Produces("text/event-stream")]
        public async Task StreamRecipeAsync(int mealIdeaId, CancellationToken cancellationToken)
        {
            var mealIdea = await mealIdeaService.GetByIdWithIngredientsAsync(mealIdeaId);
            if (mealIdea == null)
            {
                Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            var stream = await chatService.StreamRecipeAsync(mealIdea, cancellationToken);
            if (stream == null)
            {
                Response.StatusCode = StatusCodes.Status502BadGateway;
                return;
            }

            Response.ContentType = "text/event-stream; charset=utf-8";
            Response.Headers["Cache-Control"] = "no-cache";
            Response.Headers["X-Accel-Buffering"] = "no";

            var accumulated = new StringBuilder();
            try
            {
                await foreach (var delta in stream.WithCancellation(cancellationToken))
                {
                    accumulated.Append(delta);
                    await WriteEventAsync("delta", JsonSerializer.Serialize(delta), cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                await WriteEventAsync(
                    "error",
                    JsonSerializer.Serialize(
                        "The recipe model is unavailable or returned an invalid response."),
                    cancellationToken);
                return;
            }

            var (content, parseError) = chatService.ParseRecipeContent(accumulated.ToString());
            if (content == null)
            {
                await WriteEventAsync(
                    "error",
                    JsonSerializer.Serialize(
                        $"The recipe model returned an invalid response. {parseError}"),
                    cancellationToken);
                return;
            }

            await WriteEventAsync(
                "done",
                JsonSerializer.Serialize(new RecipeDTO { Content = content }, StreamJsonOptions),
                cancellationToken);
        }

        private async Task WriteEventAsync(string eventName, string data, CancellationToken cancellationToken)
        {
            await Response.WriteAsync($"event: {eventName}\ndata: {data}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
        }

        /// <summary>
        /// Reads a recipe from an image with the OCR model, then builds a recipe with
        /// the recipe generation model. The preview is not persisted; save it with
        /// POST /api/Recipes using sourceType Import.
        /// </summary>
        [HttpPost("recipes/from-image")]
        public async Task<ActionResult<RecipeDTO>> ImportRecipeFromImageAsync(
            [FromBody] RecipeImageImportRequest? request)
        {
            if (request is null || string.IsNullOrWhiteSpace(request.ImageBase64))
            {
                return BadRequest("An image is required.");
            }

            var contentType = string.IsNullOrWhiteSpace(request.ContentType)
                ? "image/png"
                : request.ContentType.Trim();

            if (!contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest("Only image files are supported.");
            }

            byte[] imageBytes;
            try
            {
                imageBytes = Convert.FromBase64String(request.ImageBase64);
            }
            catch (FormatException)
            {
                return BadRequest("The image data is not valid base64.");
            }

            if (imageBytes.Length == 0)
            {
                return BadRequest("The image is empty.");
            }

            if (imageBytes.Length > MaxImageBytes)
            {
                return BadRequest("The image must be 10 MB or smaller.");
            }

            var content = await chatService.GenerateRecipeFromImageAsync(imageBytes, contentType);
            if (content == null)
            {
                return StatusCode(StatusCodes.Status502BadGateway,
                    new[] { "The recipe could not be read from that image. Try a clearer photo." });
            }

            return Ok(new RecipeDTO { Content = content });
        }
    }
}
