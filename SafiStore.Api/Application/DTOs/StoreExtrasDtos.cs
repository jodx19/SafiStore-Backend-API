using System.ComponentModel.DataAnnotations;

namespace SafiStore.Api.Application.DTOs
{
    // ---------------- Wishlist ----------------
    public class WishlistItemDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string ProductTitle { get; set; } = string.Empty;
        public string ProductImage { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public decimal? ComparePrice { get; set; }
        public int Stock { get; set; }
        public DateTime AddedAt { get; set; }
    }

    // ---------------- Address book ----------------
    public class AddressDto
    {
        public int Id { get; set; }
        public string Label { get; set; } = "Home";
        public string FullName { get; set; } = string.Empty;
        public string? PhoneNumber { get; set; }
        public string Line1 { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string Country { get; set; } = string.Empty;
        public string PostalCode { get; set; } = string.Empty;
        public bool IsDefault { get; set; }
    }

    public class SaveAddressDto
    {
        [Required, StringLength(40)]
        public string Label { get; set; } = "Home";

        [Required, StringLength(120, MinimumLength = 2)]
        public string FullName { get; set; } = string.Empty;

        [StringLength(30)]
        public string? PhoneNumber { get; set; }

        [Required, StringLength(255, MinimumLength = 5)]
        public string Line1 { get; set; } = string.Empty;

        [Required, StringLength(80)]
        public string City { get; set; } = string.Empty;

        [Required, StringLength(80)]
        public string Country { get; set; } = string.Empty;

        [Required, StringLength(20)]
        public string PostalCode { get; set; } = string.Empty;

        public bool IsDefault { get; set; }
    }

    // ---------------- Coupons ----------------
    public class ValidateCouponDto
    {
        [Required, StringLength(40)]
        public string Code { get; set; } = string.Empty;

        [Range(0, 99999999)]
        public decimal Subtotal { get; set; }
    }

    public class CouponValidationDto
    {
        public bool Valid { get; set; }
        public string Code { get; set; } = string.Empty;
        public string? Message { get; set; }
        public string DiscountType { get; set; } = "percent";
        public decimal DiscountValue { get; set; }
        public decimal DiscountAmount { get; set; }
    }

    public class CouponDto
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string DiscountType { get; set; } = "percent";
        public decimal DiscountValue { get; set; }
        public decimal MinOrderAmount { get; set; }
        public int? MaxUses { get; set; }
        public int UsedCount { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public bool IsActive { get; set; }
    }

    public class CreateCouponDto
    {
        [Required, StringLength(40, MinimumLength = 3)]
        [RegularExpression("^[A-Za-z0-9_-]+$", ErrorMessage = "Code may only contain letters, digits, '-' and '_'.")]
        public string Code { get; set; } = string.Empty;

        [StringLength(200)]
        public string? Description { get; set; }

        [Required, RegularExpression("^(percent|fixed)$")]
        public string DiscountType { get; set; } = "percent";

        [Range(0.01, 999999)]
        public decimal DiscountValue { get; set; }

        [Range(0, 999999)]
        public decimal MinOrderAmount { get; set; }

        [Range(1, 1000000)]
        public int? MaxUses { get; set; }

        public DateTime? ExpiresAt { get; set; }
    }

    // ---------------- Admin summaries ----------------
    public class LowStockProductDto
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public int Stock { get; set; }
        public string? Sku { get; set; }
        public string CategoryName { get; set; } = string.Empty;
    }

    public class TopSellingProductDto
    {
        public int ProductId { get; set; }
        public string Title { get; set; } = string.Empty;
        public int UnitsSold { get; set; }
        public decimal Revenue { get; set; }
    }

    public class RevenuePointDto
    {
        public string Label { get; set; } = string.Empty;
        public decimal Revenue { get; set; }
        public int Orders { get; set; }
    }

    public class StatusCountDto
    {
        public string Status { get; set; } = string.Empty;
        public int Count { get; set; }
    }

    public class AdminDashboardSummaryDto
    {
        public decimal TotalRevenue { get; set; }
        public int TotalOrders { get; set; }
        public int TotalProducts { get; set; }
        public int TotalCustomers { get; set; }
        public int PendingOrders { get; set; }
        public int LowStockCount { get; set; }
        public decimal AverageOrderValue { get; set; }
        public List<StatusCountDto> OrdersByStatus { get; set; } = new();
        public List<LowStockProductDto> LowStockProducts { get; set; } = new();
        public List<TopSellingProductDto> TopProducts { get; set; } = new();
        public List<RevenuePointDto> RevenueByDay { get; set; } = new();
        public List<RevenuePointDto> RevenueByMonth { get; set; } = new();
        public List<OrderDto> RecentOrders { get; set; } = new();
        public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
    }
}
