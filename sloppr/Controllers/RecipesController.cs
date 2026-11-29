using Microsoft.AspNetCore.Mvc;
using sloppr.Content;
using sloppr.DTOs;
using sloppr.Mappers;
using sloppr.Services;

namespace sloppr.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class RecipesController(IRecipeService svc,
                                   RecipeMapper mapper) : ControllerBase
    {
        private const string MarkdownContentType = "text/markdown";

        [HttpGet]
        public async Task<ActionResult<IEnumerable<RecipeSummaryDTO>>> GetRecipesAsync()
        {
            var recipes = await svc.GetAllAsync();
            return Ok(recipes.Select(mapper.ToSummaryDto).ToList());
        }

        [HttpGet("paged")]
        public async Task<ActionResult<RecipePageDTO>> GetRecipesPagedAsync(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 24)
        {
            return Ok(await svc.GetPagedAsync(page, pageSize));
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<RecipeDocumentDTO>> GetRecipe(int id)
        {
            var recipe = await svc.GetDocumentAsync(id);
            return recipe == null ? NotFound() : recipe;
        }

        [HttpPost]
        public async Task<ActionResult<RecipeDocumentDTO>> PostRecipe(RecipeRequest request)
        {
            if (request.Content == null)
            {
                return BadRequest("Content is required.");
            }

            var recipe = await svc.AddAsync(request);
            return CreatedAtAction(nameof(GetRecipe), new { id = recipe.Id }, recipe);
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteRecipe(int id)
        {
            return await svc.DeleteAsync(id) ? NoContent() : NotFound();
        }

        [HttpGet("{id}/markdown")]
        [Produces(MarkdownContentType)]
        [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(string), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetRecipeMarkdown(int id)
        {
            var recipe = await svc.GetDocumentAsync(id);
            if (recipe == null)
            {
                return NotFound();
            }

            return Content(recipe.Markdown, $"{MarkdownContentType}; charset=utf-8");
        }

        /// <summary>
        /// Renders an unsaved recipe preview as markdown. Nothing is persisted.
        /// </summary>
        [HttpPost("markdown")]
        [Produces(MarkdownContentType)]
        [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
        public IActionResult PreviewRecipeMarkdown([FromBody] RecipeDTO recipe)
        {
            if (recipe.Content == null)
            {
                return BadRequest("Content is required.");
            }

            return Content(
                RecipeMarkdown.RenderBody(recipe.Content),
                $"{MarkdownContentType}; charset=utf-8");
        }
    }
}
