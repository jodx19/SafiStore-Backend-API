using System.ComponentModel.DataAnnotations;

namespace SafiStore.Api.Application.DTOs
{
    /// <summary>Optional line item when buying directly instead of from the cart.</summary>
    public class OrderItemInputDto
    {
        [Required]
        public int ProductId { get; set; }

        [Required]
        [Range(1, 999)]
        public int Quantity { get; set; }
    }

    /// <summary>Server-side price snapshot for one order line.</summary>
    public class OrderLineDto
    {
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public string? ImageUrl { get; set; }
        public int Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal TotalPrice { get; set; }
    }

    public class CreateOrderDto
    {
        /// <summary>Optional direct-purchase lines. When omitted the authenticated user's cart is used.</summary>
        public List<OrderItemInputDto>? Items { get; set; }

        [Required]
        [StringLength(255, MinimumLength = 5)]
        public string ShippingAddress { get; set; } = string.Empty;

        [Required]
        [StringLength(80)]
        public string City { get; set; } = string.Empty;

        [Required]
        [StringLength(80)]
        public string Country { get; set; } = string.Empty;

        [Required]
        [StringLength(20)]
        public string PostalCode { get; set; } = string.Empty;

        [StringLength(30)]
        public string? PaymentMethod { get; set; }

        [StringLength(32)]
        public string? ShippingMethod { get; set; }

        [StringLength(40)]
        public string? CouponCode { get; set; }

        [StringLength(64)]
        public string? IdempotencyKey { get; set; }
    }

    public class OrderDto
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerEmail { get; set; }

        public string ShippingAddress { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string Country { get; set; } = string.Empty;
        public string PostalCode { get; set; } = string.Empty;

        public string Status { get; set; } = "Pending";
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public DateTime? ShippedAt { get; set; }
        public DateTime? DeliveredAt { get; set; }

        public decimal SubtotalAmount { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal TaxAmount { get; set; }
        public decimal ShippingAmount { get; set; }
        public decimal TotalAmount { get; set; }
        public string? CouponCode { get; set; }
        public string? ShippingMethod { get; set; }
        public string? PaymentMethod { get; set; }
        public string? TrackingNumber { get; set; }

        /// <summary>Legacy alias kept for existing clients.</summary>
        public decimal Total => TotalAmount;

        public List<OrderLineDto> Items { get; set; } = new();
    }
}
