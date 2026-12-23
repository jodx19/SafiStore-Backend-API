using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Infrastructure.Services.Ai;

namespace SafiStore.Api.Controllers
{
    [ApiController]
    [Route("api/v1/ai")]
    [Route("api/ai")]
    public class AiController : ControllerBase
    {
        private readonly ISafiAiAssistantService _assistant;

        public AiController(ISafiAiAssistantService assistant) => _assistant = assistant;

        /// <summary>Storefront assistant chat. Public so guests can ask product/policy questions.</summary>
        [HttpPost("chat")]
        [AllowAnonymous]
        [EnableRateLimiting("ai-chat")]
        public async Task<ActionResult<ApiResponse<AiChatResponseDto>>> Chat([FromBody] AiChatRequestDto request, CancellationToken ct)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponse<AiChatResponseDto>.Error("VALIDATION_ERROR", "Invalid chat request", ModelState));

            if (string.IsNullOrWhiteSpace(request.Message))
                return BadRequest(ApiResponse<AiChatResponseDto>.Error("EMPTY_MESSAGE", "Message cannot be empty."));

            // Role is derived only from the validated JWT (ClaimTypes.Role) populated by
            // UseAuthentication(); invalid/absent tokens are treated as Guest.
            var caller = ResolveCaller();
            var response = await _assistant.AskAsync(request, caller, ct);
            return Ok(ApiResponse<AiChatResponseDto>.Ok(response, "Assistant replied"));
        }

        private AiCallerContext ResolveCaller()
        {
            if (User.Identity?.IsAuthenticated != true)
                return AiCallerContext.Guest;

            var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdValue, out var userId) || userId <= 0)
                return AiCallerContext.Guest;

            return User.IsInRole("Admin")
                ? new AiCallerContext(AiUserRole.Admin, userId)
                : new AiCallerContext(AiUserRole.Customer, userId);
        }

        /// <summary>Admin-only provider/snapshot diagnostics. Never returns API keys or PII.</summary>
        [HttpGet("diagnostics")]
        [Authorize(Roles = "Admin")]
        public async Task<ActionResult<ApiResponse<AiDiagnosticsDto>>> Diagnostics(CancellationToken ct)
        {
            var data = await _assistant.GetDiagnosticsAsync(ct);
            return Ok(ApiResponse<AiDiagnosticsDto>.Ok(data, "AI diagnostics retrieved"));
        }
    }
}
