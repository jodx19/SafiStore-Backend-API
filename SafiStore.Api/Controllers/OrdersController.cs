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
    [Route("api/v1/[controller]")]
    [Authorize]
    public class OrdersController : ControllerBase
    {
        private readonly IOrderService _orderService;

        public OrdersController(IOrderService orderService) => _orderService = orderService;

        /// <summary>
        /// Create a new order from the current user's cart (or explicit items).
        /// Prices, tax, shipping and stock are computed and validated server-side inside a transaction.
        /// Send an IdempotencyKey to make retries safe.
        /// </summary>
        [HttpPost]
        public async Task<ActionResult<ApiResponse<int>>> CreateOrder([FromBody] CreateOrderDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponse<int>.Error("VALIDATION_ERROR", "Invalid order data", ModelState));

            var userId = User.GetUserIdOrThrow();
            var result = await _orderService.CreateOrderAsync(userId, dto);

            if (!result.Success)
            {
                var code = result.ErrorCode ?? "ORDER_CREATION_FAILED";
                var message = result.Message ?? "Unable to create order";
                return code switch
                {
                    "INSUFFICIENT_STOCK" or "CONCURRENCY_CONFLICT" => Conflict(ApiResponse<int>.Error(code, message)),
                    "INVALID_COUPON" or "COUPON_NOT_FOUND" or "COUPON_INACTIVE" or "COUPON_EXPIRED" or
                    "COUPON_NOT_STARTED" or "COUPON_USAGE_LIMIT" or "COUPON_MIN_ORDER" =>
                        BadRequest(ApiResponse<int>.Error(code, message)),
                    "PRODUCT_NOT_FOUND" => BadRequest(ApiResponse<int>.Error(code, message)),
                    _ => BadRequest(ApiResponse<int>.Error(code, message))
                };
            }

            return Ok(ApiResponse<int>.Ok(result.Data, result.Message ?? "Order created successfully"));
        }

        /// <summary>Get a specific order. Only the owner or an Admin may access it.</summary>
        [HttpGet("{id:int}")]
        public async Task<ActionResult<ApiResponse<OrderDto>>> GetOrderById(int id)
        {
            var order = await _orderService.GetOrderByIdAsync(id);
            if (order == null)
                return NotFound(ApiResponse<OrderDto>.Error("NOT_FOUND", "Order not found"));

            var userId = User.GetUserIdOrThrow();
            if (order.UserId != userId && !User.IsInRole("Admin"))
                return NotFound(ApiResponse<OrderDto>.Error("NOT_FOUND", "Order not found"));

            return Ok(ApiResponse<OrderDto>.Ok(order, "Order retrieved"));
        }

        /// <summary>Get all orders for the currently authenticated user.</summary>
        [HttpGet]
        public async Task<ActionResult<ApiResponse<List<OrderDto>>>> GetMyOrders()
        {
            var userId = User.GetUserIdOrThrow();
            var orders = await _orderService.GetOrdersForUserAsync(userId);
            return Ok(ApiResponse<List<OrderDto>>.Ok(orders, "Orders retrieved"));
        }

        /// <summary>Cancel the caller's own order while it is still cancellable.</summary>
        [HttpPost("{id:int}/cancel")]
        public async Task<ActionResult<ApiResponse<OrderDto>>> CancelOrder(int id)
        {
            var userId = User.GetUserIdOrThrow();
            var result = await _orderService.CancelOrderByCustomerAsync(userId, id);
            if (!result.Success)
            {
                var code = result.ErrorCode ?? "CANCEL_FAILED";
                var message = result.Message ?? "Unable to cancel order";
                return code switch
                {
                    "NOT_FOUND" => NotFound(ApiResponse<OrderDto>.Error(code, message)),
                    "FORBIDDEN" => StatusCode(403, ApiResponse<OrderDto>.Error(code, message)),
                    "CONCURRENCY_CONFLICT" => Conflict(ApiResponse<OrderDto>.Error(code, message)),
                    _ => BadRequest(ApiResponse<OrderDto>.Error(code, message))
                };
            }

            return Ok(ApiResponse<OrderDto>.Ok(result.Data, result.Message ?? "Order cancelled"));
        }
    }
}
