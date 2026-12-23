using SafiStore.Api.Application.DTOs;

namespace SafiStore.Api.Infrastructure.Services.Ai
{
    /// <summary>
    /// PII-free summary of one of the caller's own orders. Shipping address, email and
    /// payment details are intentionally excluded.
    /// </summary>
    public sealed class CustomerOrderSnapshot
    {
        public int Id { get; init; }
        public string Status { get; init; } = string.Empty;
        public decimal TotalAmount { get; init; }
        public DateTime CreatedAt { get; init; }
        public string? TrackingNumber { get; init; }
        public List<string> Items { get; init; } = new();
    }

    public sealed class CustomerWishlistSnapshot
    {
        public string Title { get; init; } = string.Empty;
        public decimal Price { get; init; }
        public int Stock { get; init; }
    }

    /// <summary>
    /// Role-scoped data prepared for a single AI call. Only the section matching the
    /// caller's role is populated:
    ///   Guest    -> nothing private (public catalog snapshot is handled separately)
    ///   Customer -> only the signed-in caller's own order/wishlist summaries
    ///   Admin    -> store-wide aggregate dashboard summary (no customer PII)
    /// </summary>
    public sealed class AiRoleContext
    {
        public AiCallerContext Caller { get; init; } = AiCallerContext.Guest;
        public List<CustomerOrderSnapshot> CustomerOrders { get; init; } = new();
        public List<CustomerWishlistSnapshot> CustomerWishlist { get; init; } = new();
        public AdminDashboardSummaryDto? AdminSummary { get; init; }
    }

    public interface IAiRoleContextProvider
    {
        Task<AiRoleContext> GetAsync(AiCallerContext caller, CancellationToken ct = default);
    }

    /// <summary>
    /// Builds the role-scoped context. Every customer query is scoped by caller.UserId;
    /// admin data is never fetched for Guest or Customer callers.
    /// </summary>
    public class AiRoleContextProvider : IAiRoleContextProvider
    {
        private readonly IOrderService _orders;
        private readonly IWishlistService _wishlist;
        private readonly IAdminSummaryService _adminSummary;

        public AiRoleContextProvider(
            IOrderService orders,
            IWishlistService wishlist,
            IAdminSummaryService adminSummary)
        {
            _orders = orders;
            _wishlist = wishlist;
            _adminSummary = adminSummary;
        }

        public async Task<AiRoleContext> GetAsync(AiCallerContext caller, CancellationToken ct = default)
        {
            if (caller.IsAdmin)
            {
                var summary = await _adminSummary.GetSummaryAsync(ct);
                return new AiRoleContext
                {
                    Caller = caller,
                    AdminSummary = summary
                };
            }

            if (caller.IsCustomer && caller.UserId is int userId && userId > 0)
            {
                var orders = await _orders.GetOrdersForUserAsync(userId, ct);
                var wishlist = await _wishlist.GetAsync(userId, ct);

                return new AiRoleContext
                {
                    Caller = caller,
                    CustomerOrders = orders
                        .Take(10)
                        .Select(o => new CustomerOrderSnapshot
                        {
                            Id = o.Id,
                            Status = o.Status,
                            TotalAmount = o.TotalAmount,
                            CreatedAt = o.CreatedAt,
                            TrackingNumber = o.TrackingNumber,
                            Items = o.Items
                                .Take(8)
                                .Select(i => $"{i.ProductName} x{i.Quantity}")
                                .ToList()
                        })
                        .ToList(),
                    CustomerWishlist = wishlist
                        .Take(10)
                        .Select(w => new CustomerWishlistSnapshot
                        {
                            Title = w.ProductTitle,
                            Price = w.Price,
                            Stock = w.Stock
                        })
                        .ToList()
                };
            }

            return new AiRoleContext { Caller = AiCallerContext.Guest };
        }
    }
}
