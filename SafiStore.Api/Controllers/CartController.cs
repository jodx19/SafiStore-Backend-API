using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Common.Extensions;
using SafiStore.Api.Infrastructure.Services;

namespace SafiStore.Api.Controllers
{
    [ApiController]
    [Route("api/v1/[controller]")]
    [Authorize]
    public class CartController : ControllerBase
    {
        private readonly ICartService _cartService;

        public CartController(ICartService cartService) => _cartService = cartService;

        /// <summary>Get the current user's cart (items, subtotal, tax, shipping, total).</summary>
        [HttpGet]
        public async Task<ActionResult<ApiResponse<CartDto>>> GetCart()
        {
            var userId = User.GetUserIdOrThrow();
            var cart = await _cartService.GetCartAsync(userId);
            return Ok(ApiResponse<CartDto>.Ok(cart, "Cart retrieved successfully"));
        }

        /// <summary>Add an item to the cart.</summary>
        [HttpPost("items")]
        public async Task<ActionResult<ApiResponse<CartItemDto>>> AddToCart([FromBody] AddToCartDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponse<CartItemDto>.Error("VALIDATION_ERROR", "Invalid input", ModelState));

            var userId = User.GetUserIdOrThrow();
            var result = await _cartService.AddToCartAsync(userId, dto.ProductId, dto.Quantity);

            if (!result.Success)
                return MapFailure(result);

            return Ok(ApiResponse<CartItemDto>.Ok(result.Data!, result.Message ?? "Item added to cart"));
        }

        /// <summary>Update the quantity of a cart item.</summary>
        [HttpPut("items/{cartItemId:int}")]
        public async Task<ActionResult<ApiResponse<CartItemDto>>> UpdateItem(int cartItemId, [FromBody] UpdateCartItemDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponse<CartItemDto>.Error("VALIDATION_ERROR", "Invalid input", ModelState));

            var userId = User.GetUserIdOrThrow();
            var result = await _cartService.UpdateCartItemAsync(userId, cartItemId, dto.Quantity);
            if (!result.Success)
                return MapFailure(result);

            return Ok(ApiResponse<CartItemDto>.Ok(result.Data!, result.Message ?? "Cart item updated"));
        }

        /// <summary>Remove a single item from the cart.</summary>
        [HttpDelete("items/{cartItemId:int}")]
        public async Task<ActionResult<ApiResponse<object>>> RemoveItem(int cartItemId)
        {
            var userId = User.GetUserIdOrThrow();
            var result = await _cartService.RemoveFromCartAsync(userId, cartItemId);
            if (!result.Success)
            {
                var code = result.ErrorCode ?? "CART_ERROR";
                var message = result.Message ?? "Cart operation failed";
                return code == "NOT_FOUND"
                    ? NotFound(ApiResponse<object>.Error(code, message))
                    : BadRequest(ApiResponse<object>.Error(code, message));
            }

            return Ok(ApiResponse<object>.Ok(null, "Item removed"));
        }

        /// <summary>Clear all items from the current user's cart.</summary>
        [HttpDelete]
        public async Task<ActionResult<ApiResponse<object>>> ClearCart()
        {
            var userId = User.GetUserIdOrThrow();
            var result = await _cartService.ClearCartAsync(userId);
            if (!result.Success)
            {
                var code = result.ErrorCode ?? "CART_ERROR";
                var message = result.Message ?? "Cart operation failed";
                return code == "NOT_FOUND"
                    ? NotFound(ApiResponse<object>.Error(code, message))
                    : BadRequest(ApiResponse<object>.Error(code, message));
            }

            return Ok(ApiResponse<object>.Ok(null, "Cart cleared"));
        }

        private ActionResult<ApiResponse<T>> MapFailure<T>(ServiceResult<T> result)
        {
            var code = result.ErrorCode ?? "CART_ERROR";
            var message = result.Message ?? "Cart operation failed";
            return code switch
            {
                "NOT_FOUND" or "PRODUCT_NOT_FOUND" or "USER_NOT_FOUND" =>
                    NotFound(ApiResponse<T>.Error(code, message)),
                "INSUFFICIENT_STOCK" or "CONCURRENCY_CONFLICT" =>
                    Conflict(ApiResponse<T>.Error(code, message)),
                _ => BadRequest(ApiResponse<T>.Error(code, message))
            };
        }
    }
}
