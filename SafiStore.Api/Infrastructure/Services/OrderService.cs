using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Common.Extensions;
using SafiStore.Api.Data;
using SafiStore.Api.Models.Domain;

namespace SafiStore.Api.Infrastructure.Services
{
    /// <summary>
    /// Order lifecycle. Checkout runs inside an execution strategy + database transaction:
    /// server-side price snapshot, stock validation/deduction with optimistic concurrency,
    /// coupon consumption and cart clearing either all commit or all roll back.
    /// </summary>
    public class OrderService : IOrderService
    {
        private const int MaxQuantityPerLine = 999;

        private readonly AppDbContext _context;
        private readonly ILogger<OrderService> _logger;
        private readonly INotificationService _notificationService;
        private readonly ICouponService _couponService;

        public OrderService(
            AppDbContext context,
            ILogger<OrderService> logger,
            INotificationService notificationService,
            ICouponService couponService)
        {
            _context = context;
            _logger = logger;
            _notificationService = notificationService;
            _couponService = couponService;
        }

        public async Task<ServiceResult<int>> CreateOrderAsync(int userId, CreateOrderDto dto, CancellationToken ct = default)
        {
            var idempotencyKey = string.IsNullOrWhiteSpace(dto.IdempotencyKey) ? null : dto.IdempotencyKey.Trim();

            // Fast path: a previous attempt with the same key already succeeded.
            if (idempotencyKey != null)
            {
                var existingId = await _context.Orders
                    .AsNoTracking()
                    .Where(o => o.UserId == userId && o.IdempotencyKey == idempotencyKey)
                    .Select(o => (int?)o.Id)
                    .FirstOrDefaultAsync(ct);
                if (existingId.HasValue)
                    return ServiceResult<int>.SuccessResult(existingId.Value, "Order already processed");
            }

            var strategy = _context.Database.CreateExecutionStrategy();

            return await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync(ct);
                try
                {
                    // 1. Resolve requested lines: direct items or the persisted cart.
                    var directItems = dto.Items is { Count: > 0 };
                    var requested = new Dictionary<int, int>();

                    if (directItems)
                    {
                        foreach (var line in dto.Items!)
                        {
                            if (line.Quantity < 1 || line.Quantity > MaxQuantityPerLine)
                                return await FailAsync(transaction, "INVALID_QUANTITY", $"Quantity must be between 1 and {MaxQuantityPerLine}.");
                            requested[line.ProductId] = requested.GetValueOrDefault(line.ProductId) + line.Quantity;
                        }
                    }
                    else
                    {
                        var cartItems = await _context.CartItems
                            .Include(ci => ci.Cart)
                            .Where(ci => ci.Cart!.UserId == userId)
                            .ToListAsync(ct);

                        if (cartItems.Count == 0)
                            return await FailAsync(transaction, "CART_EMPTY", "Your cart is empty.");

                        foreach (var ci in cartItems)
                            requested[ci.ProductId] = requested.GetValueOrDefault(ci.ProductId) + ci.Quantity;
                    }

                    if (requested.Count == 0)
                        return await FailAsync(transaction, "CART_EMPTY", "No items to order.");

                    // 2. Load products (tracked) and validate availability.
                    var productIds = requested.Keys.ToList();
                    var products = await _context.Products
                        .Where(p => productIds.Contains(p.Id) && !p.IsDeleted)
                        .ToListAsync(ct);

                    if (products.Count != productIds.Count)
                        return await FailAsync(transaction, "PRODUCT_NOT_FOUND", "One or more products are no longer available.");

                    foreach (var product in products)
                    {
                        var qty = requested[product.Id];
                        if (product.Stock < qty)
                            return await FailAsync(transaction, "INSUFFICIENT_STOCK",
                                $"Insufficient stock for '{product.Title}'. Only {product.Stock} left.");
                    }

                    // 3. Server-side price snapshot (never trust client prices).
                    var subtotal = PricingRules.RoundMoney(products.Sum(p => p.Price * requested[p.Id]));
                    var shippingMethod = string.Equals(dto.ShippingMethod, PricingRules.ExpressMethod, StringComparison.OrdinalIgnoreCase)
                        ? PricingRules.ExpressMethod
                        : PricingRules.StandardMethod;

                    // 4. Validate and consume coupon inside the same transaction.
                    var couponResult = await _couponService.ApplyAsync(dto.CouponCode, subtotal, consume: true, ct);
                    if (!couponResult.Valid)
                        return await FailAsync(transaction, couponResult.ErrorCode ?? "INVALID_COUPON",
                            couponResult.Message ?? "Invalid coupon code.");

                    var (subtotalR, discount, tax, shipping, total) =
                        PricingRules.Totals(subtotal, couponResult.DiscountAmount, shippingMethod);

                    var now = DateTime.UtcNow;
                    var order = new Order
                    {
                        UserId = userId,
                        ShippingAddress = dto.ShippingAddress.Trim(),
                        City = dto.City.Trim(),
                        Country = dto.Country.Trim(),
                        PostalCode = dto.PostalCode.Trim(),
                        PaymentMethod = string.IsNullOrWhiteSpace(dto.PaymentMethod) ? "cod" : dto.PaymentMethod.Trim(),
                        ShippingMethod = shippingMethod,
                        CouponCode = couponResult.Coupon?.Code,
                        IdempotencyKey = idempotencyKey,
                        SubtotalAmount = subtotalR,
                        DiscountAmount = discount,
                        TaxAmount = tax,
                        ShippingAmount = shipping,
                        TotalAmount = total,
                        Status = OrderStatuses.Pending,
                        CreatedAt = now,
                        UpdatedAt = now
                    };

                    foreach (var product in products)
                    {
                        var qty = requested[product.Id];
                        order.Items.Add(new OrderItem
                        {
                            ProductId = product.Id,
                            Quantity = qty,
                            UnitPrice = product.Price
                        });

                        // Stock deduction is guarded by the concurrency tokens on Product.
                        product.Stock -= qty;
                        product.UpdatedAt = now;
                    }

                    _context.Orders.Add(order);

                    // 5. Clear the cart only when it was the source of the order.
                    if (!directItems)
                    {
                        var cartItems = await _context.CartItems
                            .Where(ci => ci.Cart!.UserId == userId)
                            .ToListAsync(ct);
                        _context.CartItems.RemoveRange(cartItems);
                    }

                    await _context.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);

                    await NotifyAdminsAsync("new_order", $"New order #{order.Id} placed - ${total:0.00}", order.Id);
                    _logger.LogInformation("Order {OrderId} created for user {UserId} ({ItemCount} lines, total {Total})",
                        order.Id, userId, order.Items.Count, total);

                    return ServiceResult<int>.SuccessResult(order.Id, "Order created successfully");
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    await transaction.RollbackAsync(ct);
                    _context.ChangeTracker.Clear();
                    _logger.LogWarning(ex, "Concurrent stock update prevented order creation for user {UserId}", userId);
                    return ServiceResult<int>.Fail("CONCURRENCY_CONFLICT",
                        "Some items were updated by another shopper. Please review your cart and try again.");
                }
                catch (DbUpdateException ex) when (idempotencyKey != null && ex.IsUniqueConstraintViolation())
                {
                    await transaction.RollbackAsync(ct);
                    _context.ChangeTracker.Clear();
                    var existingId = await _context.Orders
                        .AsNoTracking()
                        .Where(o => o.UserId == userId && o.IdempotencyKey == idempotencyKey)
                        .Select(o => (int?)o.Id)
                        .FirstOrDefaultAsync(ct);
                    if (existingId.HasValue)
                        return ServiceResult<int>.SuccessResult(existingId.Value, "Order already processed");
                    return ServiceResult<int>.Fail("ORDER_CREATION_FAILED", "Unable to place order. Please try again.");
                }
                catch (Exception ex)
                {
                    await transaction.RollbackAsync(ct);
                    _context.ChangeTracker.Clear();
                    _logger.LogError(ex, "Order creation failed for user {UserId}", userId);
                    return ServiceResult<int>.Fail("ORDER_CREATION_FAILED", "Unable to place order. Please try again.");
                }
            });
        }

        public async Task<OrderDto?> GetOrderByIdAsync(int id, CancellationToken ct = default)
        {
            return await _context.Orders
                .AsNoTracking()
                .Where(o => o.Id == id)
                .Select(OrderProjection)
                .FirstOrDefaultAsync(ct);
        }

        public async Task<List<OrderDto>> GetOrdersForUserAsync(int userId, CancellationToken ct = default)
        {
            return await _context.Orders
                .AsNoTracking()
                .Where(o => o.UserId == userId)
                .OrderByDescending(o => o.CreatedAt)
                .Select(OrderProjection)
                .ToListAsync(ct);
        }

        public async Task<(List<OrderDto> Orders, int Total)> GetAllOrdersAsync(
            int page = 1, int pageSize = 20, string? status = null, CancellationToken ct = default)
        {
            var query = _context.Orders.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(status))
            {
                var normalized = OrderStatuses.Normalize(status);
                if (normalized != null)
                {
                    query = normalized == OrderStatuses.Pending
                        ? query.Where(o => o.Status == OrderStatuses.Pending || o.Status == OrderStatuses.LegacyConfirmed)
                        : query.Where(o => o.Status == normalized);
                }
            }

            var total = await query.CountAsync(ct);
            var orders = await query
                .OrderByDescending(o => o.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(OrderProjection)
                .ToListAsync(ct);

            return (orders, total);
        }

        public async Task<ServiceResult<OrderDto>> UpdateOrderStatusAsync(int orderId, string status, CancellationToken ct = default)
        {
            var normalized = OrderStatuses.Normalize(status);
            if (normalized == null)
                return ServiceResult<OrderDto>.Fail("INVALID_STATUS",
                    $"Unknown status. Allowed values: {string.Join(", ", OrderStatuses.All)}.");

            var order = await _context.Orders
                .Include(o => o.Items)
                    .ThenInclude(oi => oi.Product)
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);

            if (order == null)
                return ServiceResult<OrderDto>.Fail("NOT_FOUND", "Order not found.");

            if (string.Equals(order.Status, normalized, StringComparison.OrdinalIgnoreCase))
                return ServiceResult<OrderDto>.SuccessResult(await LoadDtoAsync(order.Id, ct), "Order status unchanged.");

            if (!OrderStatuses.CanTransition(order.Status, normalized))
                return ServiceResult<OrderDto>.Fail("INVALID_TRANSITION",
                    $"Cannot change order status from {order.Status} to {normalized}.");

            try
            {
                ApplyStatusChange(order, normalized);
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                _context.ChangeTracker.Clear();
                _logger.LogWarning(ex, "Concurrent modification while updating order {OrderId}", orderId);
                return ServiceResult<OrderDto>.Fail("CONCURRENCY_CONFLICT", "The order or its stock changed concurrently. Please reload and try again.");
            }

            await NotifyUserAsync(order.UserId, "order_status", $"Order #{order.Id} status updated to {normalized}", order.Id);
            return ServiceResult<OrderDto>.SuccessResult(await LoadDtoAsync(order.Id, ct), "Order status updated successfully");
        }

        public async Task<ServiceResult<OrderDto>> CancelOrderByCustomerAsync(int userId, int orderId, CancellationToken ct = default)
        {
            var order = await _context.Orders
                .Include(o => o.Items)
                    .ThenInclude(oi => oi.Product)
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);

            if (order == null)
                return ServiceResult<OrderDto>.Fail("NOT_FOUND", "Order not found.");
            if (order.UserId != userId)
                return ServiceResult<OrderDto>.Fail("FORBIDDEN", "You can only cancel your own orders.");
            if (string.Equals(order.Status, OrderStatuses.Cancelled, StringComparison.OrdinalIgnoreCase) ||
                !OrderStatuses.CanTransition(order.Status, OrderStatuses.Cancelled))
                return ServiceResult<OrderDto>.Fail("INVALID_TRANSITION",
                    $"Orders in status '{order.Status}' can no longer be cancelled.");

            try
            {
                ApplyStatusChange(order, OrderStatuses.Cancelled);
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                _context.ChangeTracker.Clear();
                _logger.LogWarning(ex, "Concurrent modification while cancelling order {OrderId}", orderId);
                return ServiceResult<OrderDto>.Fail("CONCURRENCY_CONFLICT", "The order or its stock changed concurrently. Please reload and try again.");
            }

            return ServiceResult<OrderDto>.SuccessResult(await LoadDtoAsync(order.Id, ct), "Order cancelled successfully");
        }

        private void ApplyStatusChange(Order order, string normalizedStatus)
        {
            var now = DateTime.UtcNow;

            if (normalizedStatus == OrderStatuses.Cancelled && !string.Equals(order.Status, OrderStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
            {
                foreach (var item in order.Items)
                {
                    if (item.Product != null)
                    {
                        item.Product.Stock += item.Quantity;
                        item.Product.UpdatedAt = now;
                    }
                }
            }

            order.Status = normalizedStatus;
            order.UpdatedAt = now;

            if (normalizedStatus == OrderStatuses.Shipped)
            {
                order.ShippedAt ??= now;
                order.TrackingNumber ??= $"SAF-{order.Id:D6}-{now:yyMMdd}";
            }
            if (normalizedStatus == OrderStatuses.Delivered)
                order.DeliveredAt ??= now;
        }

        private async Task<OrderDto> LoadDtoAsync(int orderId, CancellationToken ct)
        {
            return await _context.Orders
                .AsNoTracking()
                .Where(o => o.Id == orderId)
                .Select(OrderProjection)
                .FirstAsync(ct);
        }

        private static async Task<ServiceResult<int>> FailAsync(
            Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, string code, string message)
        {
            await transaction.RollbackAsync();
            return ServiceResult<int>.Fail(code, message);
        }

        private async Task NotifyAdminsAsync(string type, string message, int? orderId = null)
        {
            try
            {
                var adminIds = await _context.Users
                    .Where(u => u.Role == "Admin" && u.IsActive)
                    .Select(u => u.Id)
                    .ToListAsync();

                foreach (var adminId in adminIds)
                    await _notificationService.CreateNotificationAsync(adminId, type, message, orderId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to notify admins about order event");
            }
        }

        private async Task NotifyUserAsync(int userId, string type, string message, int? orderId)
        {
            try
            {
                await _notificationService.CreateNotificationAsync(userId, type, message, orderId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to create order notification for user {UserId}", userId);
            }
        }

        private static readonly Expression<Func<Order, OrderDto>> OrderProjection = o => new OrderDto
        {
            Id = o.Id,
            UserId = o.UserId,
            CustomerName = o.User != null ? (o.User.FirstName + " " + o.User.LastName).Trim() : null,
            CustomerEmail = o.User != null ? o.User.Email : null,
            ShippingAddress = o.ShippingAddress,
            City = o.City,
            Country = o.Country,
            PostalCode = o.PostalCode,
            Status = o.Status == OrderStatuses.Pending || o.Status == OrderStatuses.LegacyConfirmed
                ? OrderStatuses.Pending
                : o.Status,
            CreatedAt = o.CreatedAt,
            UpdatedAt = o.UpdatedAt,
            ShippedAt = o.ShippedAt,
            DeliveredAt = o.DeliveredAt,
            SubtotalAmount = o.SubtotalAmount,
            DiscountAmount = o.DiscountAmount,
            TaxAmount = o.TaxAmount,
            ShippingAmount = o.ShippingAmount,
            TotalAmount = o.TotalAmount,
            CouponCode = o.CouponCode,
            ShippingMethod = o.ShippingMethod,
            PaymentMethod = o.PaymentMethod,
            TrackingNumber = o.TrackingNumber,
            Items = o.Items.Select(i => new OrderLineDto
            {
                ProductId = i.ProductId,
                ProductName = i.Product != null ? i.Product.Title : string.Empty,
                ImageUrl = i.Product != null ? i.Product.ImageUrl : null,
                Quantity = i.Quantity,
                UnitPrice = i.UnitPrice,
                TotalPrice = i.Quantity * i.UnitPrice
            }).ToList()
        };
    }
}
