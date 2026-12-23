using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Infrastructure.Services;
using SafiStore.Api.Models.Domain;

namespace SafiStore.Api.Controllers
{
    [Route("api/v1/[controller]")]
    [ApiController]
    [Authorize(Roles = "Admin")]
    public class AdminController : ControllerBase
    {
        private readonly IOrderService _orderService;
        private readonly IUserService _userService;
        private readonly ICouponService _couponService;
        private readonly IAdminSummaryService _summaryService;
        private readonly UserManager<ApplicationUser> _userManager;

        public AdminController(
            IOrderService orderService,
            IUserService userService,
            ICouponService couponService,
            IAdminSummaryService summaryService,
            UserManager<ApplicationUser> userManager)
        {
            _orderService = orderService;
            _userService = userService;
            _couponService = couponService;
            _summaryService = summaryService;
            _userManager = userManager;
        }

        /// <summary>Real database-backed sales/inventory summary for the admin dashboard.</summary>
        [HttpGet("summary")]
        public async Task<ActionResult<ApiResponse<AdminDashboardSummaryDto>>> GetSummary()
        {
            var summary = await _summaryService.GetSummaryAsync();
            return Ok(ApiResponse<AdminDashboardSummaryDto>.Ok(summary, "Summary retrieved"));
        }

        [HttpGet("inventory/low-stock")]
        public async Task<ActionResult<ApiResponse<List<LowStockProductDto>>>> GetLowStock([FromQuery] int threshold = 10)
        {
            var items = await _summaryService.GetLowStockAsync(threshold);
            return Ok(ApiResponse<List<LowStockProductDto>>.Ok(items, "Low-stock products retrieved"));
        }

        /// <summary>Get paginated orders (optionally filtered by status).</summary>
        [HttpGet("orders")]
        public async Task<ActionResult<ApiResponse<object>>> GetAllOrders(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            [FromQuery] string? status = null)
        {
            if (page < 1) page = 1;
            if (pageSize < 1 || pageSize > 100) pageSize = 20;

            var (orders, total) = await _orderService.GetAllOrdersAsync(page, pageSize, status);
            var payload = new
            {
                orders,
                pagination = new
                {
                    page,
                    pageSize,
                    total,
                    totalPages = (int)Math.Ceiling((double)total / pageSize)
                }
            };
            return Ok(ApiResponse<object>.Ok(payload, "Orders retrieved successfully"));
        }

        /// <summary>Get all users.</summary>
        [HttpGet("users")]
        public async Task<ActionResult<ApiResponse<object>>> GetAllUsers(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20)
        {
            if (page < 1) page = 1;
            if (pageSize < 1 || pageSize > 100) pageSize = 20;

            var (users, total) = await _userService.GetAllUsersAsync(page, pageSize);
            var payload = new
            {
                users,
                pagination = new
                {
                    page,
                    pageSize,
                    total,
                    totalPages = (int)Math.Ceiling((double)total / pageSize)
                }
            };
            return Ok(ApiResponse<object>.Ok(payload, "Users retrieved successfully"));
        }

        /// <summary>Delete a user by ID. Users with order/review history cannot be deleted.</summary>
        [HttpDelete("users/{id:int}")]
        public async Task<ActionResult<ApiResponse<object>>> DeleteUser(int id)
        {
            try
            {
                await _userService.DeleteUserAsync(id);
                return Ok(ApiResponse<object>.Ok(null, "User deleted successfully"));
            }
            catch (ArgumentException)
            {
                return NotFound(ApiResponse<object>.Error("NOT_FOUND", "User not found"));
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(ApiResponse<object>.Error("USER_HAS_HISTORY", ex.Message));
            }
        }

        /// <summary>Move an order through the validated lifecycle: Pending -> Processing -> Shipped -> Delivered, or Cancelled.</summary>
        [HttpPut("orders/{id:int}/status")]
        public async Task<ActionResult<ApiResponse<OrderDto>>> UpdateOrderStatus(int id, [FromBody] UpdateOrderStatusDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponse<OrderDto>.Error("VALIDATION_ERROR", "Invalid status data", ModelState));

            var result = await _orderService.UpdateOrderStatusAsync(id, dto.Status);
            if (!result.Success || result.Data == null)
            {
                var code = result.ErrorCode ?? "ORDER_ERROR";
                var message = result.Message ?? "Unable to update order status";
                return code switch
                {
                    "NOT_FOUND" => NotFound(ApiResponse<OrderDto>.Error(code, message)),
                    "CONCURRENCY_CONFLICT" => Conflict(ApiResponse<OrderDto>.Error(code, message)),
                    _ => BadRequest(ApiResponse<OrderDto>.Error(code, message))
                };
            }

            return Ok(ApiResponse<OrderDto>.Ok(result.Data, result.Message ?? "Order status updated successfully"));
        }

        [HttpPost("orders/{id:int}/cancel")]
        public async Task<ActionResult<ApiResponse<OrderDto>>> CancelOrder(int id)
        {
            var result = await _orderService.UpdateOrderStatusAsync(id, OrderStatuses.Cancelled);
            if (!result.Success || result.Data == null)
            {
                var code = result.ErrorCode ?? "ORDER_ERROR";
                var message = result.Message ?? "Unable to cancel order";
                return code switch
                {
                    "NOT_FOUND" => NotFound(ApiResponse<OrderDto>.Error(code, message)),
                    "CONCURRENCY_CONFLICT" => Conflict(ApiResponse<OrderDto>.Error(code, message)),
                    _ => BadRequest(ApiResponse<OrderDto>.Error(code, message))
                };
            }

            return Ok(ApiResponse<OrderDto>.Ok(result.Data, result.Message ?? "Order cancelled successfully"));
        }

        /// <summary>Create a new admin user.</summary>
        [HttpPost("users")]
        public async Task<ActionResult<ApiResponse<object>>> CreateAdmin([FromBody] CreateAdminRequest request)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponse<object>.Error("VALIDATION_ERROR", "Invalid data", ModelState));

            var existingUser = await _userManager.FindByEmailAsync(request.Email);
            if (existingUser != null)
                return Conflict(ApiResponse<object>.Error("DUPLICATE_EMAIL", "Email already registered"));

            var user = new ApplicationUser
            {
                UserName = request.Email,
                Email = request.Email,
                FirstName = request.FirstName,
                LastName = request.LastName,
                EmailConfirmed = true,
                IsActive = true,
                Role = "Admin",
                CreatedAt = DateTime.UtcNow
            };

            var result = await _userManager.CreateAsync(user, request.Password);
            if (!result.Succeeded)
                return BadRequest(ApiResponse<object>.Error("CREATION_FAILED",
                    string.Join(" ", result.Errors.Select(e => e.Description))));

            await _userManager.AddToRoleAsync(user, "Admin");
            return Ok(ApiResponse<object>.Ok(new { user.Id, user.Email, user.FirstName, user.LastName }, "Admin created successfully"));
        }

        // ---------------- Coupons ----------------

        [HttpGet("coupons")]
        public async Task<ActionResult<ApiResponse<List<CouponDto>>>> GetCoupons()
        {
            var coupons = await _couponService.GetAllAsync();
            return Ok(ApiResponse<List<CouponDto>>.Ok(coupons, "Coupons retrieved"));
        }

        [HttpPost("coupons")]
        public async Task<ActionResult<ApiResponse<CouponDto>>> CreateCoupon([FromBody] CreateCouponDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponse<CouponDto>.Error("VALIDATION_ERROR", "Invalid coupon data", ModelState));

            var result = await _couponService.CreateAsync(dto);
            if (!result.Success || result.Data == null)
                return Conflict(ApiResponse<CouponDto>.Error(result.ErrorCode ?? "COUPON_ERROR", result.Message ?? "Unable to create coupon"));

            return Ok(ApiResponse<CouponDto>.Ok(result.Data, result.Message ?? "Coupon created"));
        }

        [HttpDelete("coupons/{id:int}")]
        public async Task<ActionResult<ApiResponse<bool>>> DeactivateCoupon(int id)
        {
            var result = await _couponService.DeactivateAsync(id);
            if (!result.Success)
                return NotFound(ApiResponse<bool>.Error("NOT_FOUND", result.Message ?? "Coupon not found"));
            return Ok(ApiResponse<bool>.Ok(true, result.Message ?? "Coupon deactivated"));
        }
    }

    public class CreateAdminRequest
    {
        [Required, StringLength(100, MinimumLength = 2)]
        public string FirstName { get; set; } = string.Empty;

        [Required, StringLength(100, MinimumLength = 2)]
        public string LastName { get; set; } = string.Empty;

        [Required, EmailAddress, StringLength(256)]
        public string Email { get; set; } = string.Empty;

        [Required, StringLength(100, MinimumLength = 8)]
        public string Password { get; set; } = string.Empty;
    }
}
