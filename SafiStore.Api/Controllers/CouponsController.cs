using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Infrastructure.Services;

namespace SafiStore.Api.Controllers
{
    [ApiController]
    [Route("api/v1/coupons")]
    [Authorize]
    public class CouponsController : ControllerBase
    {
        private readonly ICouponService _couponService;
        public CouponsController(ICouponService couponService) => _couponService = couponService;

        /// <summary>Validate a promo code against a cart subtotal (does not consume the coupon).</summary>
        [HttpPost("validate")]
        public async Task<ActionResult<ApiResponse<CouponValidationDto>>> Validate([FromBody] ValidateCouponDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponse<CouponValidationDto>.Error("VALIDATION_ERROR", "Invalid coupon data", ModelState));

            var result = await _couponService.ValidateAsync(dto.Code, dto.Subtotal);
            return Ok(ApiResponse<CouponValidationDto>.Ok(result, result.Message ?? (result.Valid ? "Coupon applied" : "Invalid coupon")));
        }
    }
}
