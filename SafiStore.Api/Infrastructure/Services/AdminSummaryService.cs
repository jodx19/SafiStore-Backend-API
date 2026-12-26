using System.Linq;
using Microsoft.EntityFrameworkCore;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Data;
using SafiStore.Api.Models.Domain;

namespace SafiStore.Api.Infrastructure.Services
{
    public interface IAdminSummaryService
    {
        Task<AdminDashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default);
        Task<List<LowStockProductDto>> GetLowStockAsync(int threshold = 10, CancellationToken ct = default);
    }

    /// <summary>
    /// Real, database-backed admin metrics. No mock numbers: every figure is computed from
    /// stored orders/products so the dashboard matches what customers actually bought.
    /// </summary>
    public class AdminSummaryService : IAdminSummaryService
    {
        private readonly AppDbContext _context;

        public AdminSummaryService(AppDbContext context) => _context = context;

        public async Task<AdminDashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

            var orders = await _context.Orders
                .AsNoTracking()
                .Include(o => o.User)
                .Include(o => o.Items)
                    .ThenInclude(i => i.Product)
                .OrderByDescending(o => o.CreatedAt)
                .Take(2000)
                .ToListAsync(ct);

            var nonCancelled = orders
                .Where(o => OrderStatuses.Normalize(o.Status) != OrderStatuses.Cancelled)
                .ToList();
            var totalRevenue = PricingRules.RoundMoney(nonCancelled.Sum(o => o.TotalAmount));
            var totalOrders = orders.Count;

            var totalProducts = await _context.Products.CountAsync(p => !p.IsDeleted, ct);
            var totalCustomers = await _context.Users.CountAsync(u => u.Role == "Customer", ct);
            var pendingOrders = orders.Count(o => OrderStatuses.Normalize(o.Status) == OrderStatuses.Pending);

            var lowStock = await _context.Products
                .AsNoTracking()
                .Where(p => !p.IsDeleted && p.Stock <= 10)
                .OrderBy(p => p.Stock)
                .Select(p => new LowStockProductDto
                {
                    Id = p.Id,
                    Title = p.Title,
                    Stock = p.Stock,
                    Sku = p.Sku,
                    CategoryName = p.Category != null ? p.Category.Name : string.Empty
                })
                .ToListAsync(ct);

            var ordersByStatus = orders
                .GroupBy(o => OrderStatuses.Normalize(o.Status) ?? o.Status)
                .Select(g => new StatusCountDto { Status = g.Key, Count = g.Count() })
                .OrderByDescending(x => x.Count)
                .ToList();

            var topProducts = nonCancelled
                .SelectMany(o => o.Items.Select(i => new
                {
                    ProductId = i.ProductId,
                    Title = i.Product != null ? i.Product.Title : $"Product #{i.ProductId}",
                    Quantity = i.Quantity,
                    Revenue = i.UnitPrice * i.Quantity
                }))
                .GroupBy(x => new { x.ProductId, x.Title })
                .Select(g => new TopSellingProductDto
                {
                    ProductId = g.Key.ProductId,
                    Title = g.Key.Title,
                    UnitsSold = g.Sum(x => x.Quantity),
                    Revenue = PricingRules.RoundMoney(g.Sum(x => x.Revenue))
                })
                .OrderByDescending(x => x.UnitsSold)
                .ThenByDescending(x => x.Revenue)
                .Take(5)
                .ToList();

            // Last 7 days revenue trend (UTC dates).
            var revenueByDay = Enumerable.Range(0, 7)
                .Select(offset => now.Date.AddDays(-6 + offset))
                .Select(day =>
                {
                    var dayOrders = nonCancelled.Where(o => o.CreatedAt.Date == day).ToList();
                    return new RevenuePointDto
                    {
                        Label = day.ToString("MMM dd"),
                        Revenue = PricingRules.RoundMoney(dayOrders.Sum(o => o.TotalAmount)),
                        Orders = dayOrders.Count
                    };
                })
                .ToList();

            // Last 6 months revenue trend.
            var revenueByMonth = Enumerable.Range(0, 6)
                .Select(offset => monthStart.AddMonths(-5 + offset))
                .Select(month =>
                {
                    var monthOrders = nonCancelled
                        .Where(o => o.CreatedAt.Year == month.Year && o.CreatedAt.Month == month.Month)
                        .ToList();
                    return new RevenuePointDto
                    {
                        Label = month.ToString("MMM yyyy"),
                        Revenue = PricingRules.RoundMoney(monthOrders.Sum(o => o.TotalAmount)),
                        Orders = monthOrders.Count
                    };
                })
                .ToList();

            var recentOrders = orders
                .Take(5)
                .Select(o => new OrderDto
                {
                    Id = o.Id,
                    UserId = o.UserId,
                    CustomerName = o.User != null ? $"{o.User.FirstName} {o.User.LastName}".Trim() : null,
                    CustomerEmail = o.User?.Email,
                    Status = OrderStatuses.Normalize(o.Status) ?? o.Status,
                    TotalAmount = o.TotalAmount,
                    SubtotalAmount = o.SubtotalAmount,
                    DiscountAmount = o.DiscountAmount,
                    TaxAmount = o.TaxAmount,
                    ShippingAmount = o.ShippingAmount,
                    CreatedAt = o.CreatedAt,
                    TrackingNumber = o.TrackingNumber,
                    Items = o.Items.Select(i => new OrderLineDto
                    {
                        ProductId = i.ProductId,
                        ProductName = i.Product?.Title ?? string.Empty,
                        ImageUrl = i.Product?.ImageUrl,
                        Quantity = i.Quantity,
                        UnitPrice = i.UnitPrice,
                        TotalPrice = i.UnitPrice * i.Quantity
                    }).ToList()
                })
                .ToList();

            return new AdminDashboardSummaryDto
            {
                TotalRevenue = totalRevenue,
                TotalOrders = totalOrders,
                TotalProducts = totalProducts,
                TotalCustomers = totalCustomers,
                PendingOrders = pendingOrders,
                LowStockCount = lowStock.Count,
                AverageOrderValue = nonCancelled.Count == 0
                    ? 0m
                    : PricingRules.RoundMoney(totalRevenue / nonCancelled.Count),
                OrdersByStatus = ordersByStatus,
                LowStockProducts = lowStock.Take(10).ToList(),
                TopProducts = topProducts,
                RevenueByDay = revenueByDay,
                RevenueByMonth = revenueByMonth,
                RecentOrders = recentOrders,
                GeneratedAt = now
            };
        }

        public async Task<List<LowStockProductDto>> GetLowStockAsync(int threshold = 10, CancellationToken ct = default)
        {
            if (threshold < 0) threshold = 0;
            return await _context.Products
                .AsNoTracking()
                .Where(p => !p.IsDeleted && p.Stock <= threshold)
                .OrderBy(p => p.Stock)
                .Select(p => new LowStockProductDto
                {
                    Id = p.Id,
                    Title = p.Title,
                    Stock = p.Stock,
                    Sku = p.Sku,
                    CategoryName = p.Category != null ? p.Category.Name : string.Empty
                })
                .ToListAsync(ct);
        }
    }
}
