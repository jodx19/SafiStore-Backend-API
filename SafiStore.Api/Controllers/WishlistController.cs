using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Common.Extensions;
using SafiStore.Api.Infrastructure.Services;

namespace SafiStore.Api.Controllers
{
    [ApiController]
    [Route("api/v1/wishlist")]
    [Authorize]
    public class WishlistController : ControllerBase
    {
        private readonly IWishlistService _wishlistService;
        public WishlistController(IWishlistService wishlistService) => _wishlistService = wishlistService;

        [HttpGet]
        public async Task<ActionResult<ApiResponse<List<WishlistItemDto>>>> GetAll()
        {
            var items = await _wishlistService.GetAsync(User.GetUserIdOrThrow());
            return Ok(ApiResponse<List<WishlistItemDto>>.Ok(items, "Wishlist retrieved"));
        }

        [HttpPost("{productId:int}")]
        public async Task<ActionResult<ApiResponse<WishlistItemDto>>> Add(int productId)
        {
            var result = await _wishlistService.AddAsync(User.GetUserIdOrThrow(), productId);
            if (!result.Success || result.Data == null)
            {
                var code = result.ErrorCode ?? "WISHLIST_FAILED";
                return code == "PRODUCT_NOT_FOUND"
                    ? NotFound(ApiResponse<WishlistItemDto>.Error(code, result.Message ?? "Product not found"))
                    : BadRequest(ApiResponse<WishlistItemDto>.Error(code, result.Message ?? "Unable to add to wishlist"));
            }
            return Ok(ApiResponse<WishlistItemDto>.Ok(result.Data, result.Message ?? "Added to wishlist"));
        }

        [HttpDelete("{productId:int}")]
        public async Task<ActionResult<ApiResponse<bool>>> Remove(int productId)
        {
            var result = await _wishlistService.RemoveAsync(User.GetUserIdOrThrow(), productId);
            return Ok(ApiResponse<bool>.Ok(true, result.Message ?? "Removed from wishlist"));
        }
    }
}
