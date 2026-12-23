using Microsoft.EntityFrameworkCore;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Data;
using SafiStore.Api.Models.Domain;

namespace SafiStore.Api.Infrastructure.Services
{
    public class CouponApplication
    {
        public bool Valid { get; init; }
        public Coupon? Coupon { get; init; }
        public decimal DiscountAmount { get; init; }
        public string? ErrorCode { get; init; }
        public string? Message { get; init; }
    }

    public interface ICouponService
    {
        Task<CouponApplication> ApplyAsync(string? code, decimal subtotal, bool consume, CancellationToken ct = default);
        Task<CouponValidationDto> ValidateAsync(string code, decimal subtotal, CancellationToken ct = default);
        Task<List<CouponDto>> GetAllAsync(CancellationToken ct = default);
        Task<ServiceResult<CouponDto>> CreateAsync(CreateCouponDto dto, CancellationToken ct = default);
        Task<ServiceResult<bool>> DeactivateAsync(int id, CancellationToken ct = default);
    }

    public class CouponService : ICouponService
    {
        private readonly AppDbContext _context;

        public CouponService(AppDbContext context) => _context = context;

        public async Task<CouponApplication> ApplyAsync(string? code, decimal subtotal, bool consume, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(code))
                return new CouponApplication { Valid = true, DiscountAmount = 0m };

            var normalized = code.Trim().ToUpperInvariant();
            var coupon = await _context.Coupons.FirstOrDefaultAsync(c => c.Code == normalized, ct);
            if (coupon == null)
                return Invalid("COUPON_NOT_FOUND", "Invalid coupon code.");
            if (!coupon.IsActive)
                return Invalid("COUPON_INACTIVE", "This coupon is no longer active.");

            var now = DateTime.UtcNow;
            if (coupon.StartsAt.HasValue && coupon.StartsAt.Value > now)
                return Invalid("COUPON_NOT_STARTED", "This coupon is not active yet.");
            if (coupon.ExpiresAt.HasValue && coupon.ExpiresAt.Value < now)
                return Invalid("COUPON_EXPIRED", "This coupon has expired.");
            if (coupon.MaxUses.HasValue && coupon.UsedCount >= coupon.MaxUses.Value)
                return Invalid("COUPON_USAGE_LIMIT", "This coupon has reached its usage limit.");
            if (subtotal < coupon.MinOrderAmount)
                return Invalid("COUPON_MIN_ORDER",
                    $"This coupon requires a minimum order of ${coupon.MinOrderAmount:0.00}.");

            var discount = coupon.DiscountType.Equals("fixed", StringComparison.OrdinalIgnoreCase)
                ? coupon.DiscountValue
                : subtotal * coupon.DiscountValue / 100m;
            discount = Math.Min(PricingRules.RoundMoney(discount), PricingRules.RoundMoney(subtotal));

            if (consume)
                coupon.UsedCount += 1;

            return new CouponApplication { Valid = true, Coupon = coupon, DiscountAmount = discount };
        }

        public async Task<CouponValidationDto> ValidateAsync(string code, decimal subtotal, CancellationToken ct = default)
        {
            var result = await ApplyAsync(code, subtotal, consume: false, ct);
            return new CouponValidationDto
            {
                Valid = result.Valid,
                Code = (result.Coupon?.Code ?? code ?? string.Empty).Trim().ToUpperInvariant(),
                Message = result.Valid
                    ? (result.Coupon == null ? "Coupon applied." : $"Coupon {result.Coupon.Code} applied.")
                    : result.Message,
                DiscountType = result.Coupon?.DiscountType ?? "percent",
                DiscountValue = result.Coupon?.DiscountValue ?? 0m,
                DiscountAmount = result.DiscountAmount
            };
        }

        public async Task<List<CouponDto>> GetAllAsync(CancellationToken ct = default)
        {
            return await _context.Coupons
                .AsNoTracking()
                .OrderByDescending(c => c.Id)
                .Select(c => new CouponDto
                {
                    Id = c.Id,
                    Code = c.Code,
                    Description = c.Description,
                    DiscountType = c.DiscountType,
                    DiscountValue = c.DiscountValue,
                    MinOrderAmount = c.MinOrderAmount,
                    MaxUses = c.MaxUses,
                    UsedCount = c.UsedCount,
                    ExpiresAt = c.ExpiresAt,
                    IsActive = c.IsActive
                })
                .ToListAsync(ct);
        }

        public async Task<ServiceResult<CouponDto>> CreateAsync(CreateCouponDto dto, CancellationToken ct = default)
        {
            var code = dto.Code.Trim().ToUpperInvariant();
            if (await _context.Coupons.AnyAsync(c => c.Code == code, ct))
                return ServiceResult<CouponDto>.Fail("COUPON_EXISTS", "A coupon with this code already exists.");
            if (dto.DiscountType == "percent" && dto.DiscountValue > 100m)
                return ServiceResult<CouponDto>.Fail("INVALID_DISCOUNT", "Percent discount cannot exceed 100.");
            if (dto.ExpiresAt.HasValue && dto.ExpiresAt.Value <= DateTime.UtcNow)
                return ServiceResult<CouponDto>.Fail("INVALID_EXPIRY", "Expiry must be in the future.");

            var coupon = new Coupon
            {
                Code = code,
                Description = dto.Description?.Trim(),
                DiscountType = dto.DiscountType,
                DiscountValue = PricingRules.RoundMoney(dto.DiscountValue),
                MinOrderAmount = PricingRules.RoundMoney(dto.MinOrderAmount),
                MaxUses = dto.MaxUses,
                ExpiresAt = dto.ExpiresAt,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            _context.Coupons.Add(coupon);
            await _context.SaveChangesAsync(ct);

            return ServiceResult<CouponDto>.SuccessResult(new CouponDto
            {
                Id = coupon.Id,
                Code = coupon.Code,
                Description = coupon.Description,
                DiscountType = coupon.DiscountType,
                DiscountValue = coupon.DiscountValue,
                MinOrderAmount = coupon.MinOrderAmount,
                MaxUses = coupon.MaxUses,
                UsedCount = coupon.UsedCount,
                ExpiresAt = coupon.ExpiresAt,
                IsActive = coupon.IsActive
            }, "Coupon created.");
        }

        public async Task<ServiceResult<bool>> DeactivateAsync(int id, CancellationToken ct = default)
        {
            var coupon = await _context.Coupons.FindAsync(new object[] { id }, ct);
            if (coupon == null)
                return ServiceResult<bool>.Fail("NOT_FOUND", "Coupon not found.");
            coupon.IsActive = false;
            await _context.SaveChangesAsync(ct);
            return ServiceResult<bool>.SuccessResult(true, "Coupon deactivated.");
        }

        private static CouponApplication Invalid(string code, string message) =>
            new() { Valid = false, ErrorCode = code, Message = message };
    }
}
