using System.Text;
using Microsoft.EntityFrameworkCore;
using SafiStore.Api.Data;
using SafiStore.Api.Models.Domain;

namespace SafiStore.Api.Infrastructure.Services.Ai
{
    public sealed class SnapshotProduct
    {
        public int Id { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string? Brand { get; init; }
        public string? Sku { get; init; }
        public decimal Price { get; init; }
        public decimal? ComparePrice { get; init; }
        public int Stock { get; init; }
        public decimal Rating { get; init; }
        public int ReviewCount { get; init; }
    }

    /// <summary>
    /// Public, PII-free store snapshot used to ground assistant answers.
    /// Only catalog fields are selected; users, orders, addresses, carts and tokens never enter it.
    /// </summary>
    public sealed class StoreSnapshot
    {
        public DateTime GeneratedAt { get; init; } = DateTime.UtcNow;
        public int TotalProducts { get; init; }
        public int InStockCount { get; init; }
        public List<string> Categories { get; init; } = new();
        public List<SnapshotProduct> Products { get; init; } = new();

        public string ToPromptContext()
        {
            const int maxProducts = 60;
            var sb = new StringBuilder();
            sb.AppendLine("STORE POLICIES (authoritative):");
            sb.AppendLine($"- Currency: USD. Sales tax: {PricingRules.TaxRate * 100m:0}% applied after discounts.");
            sb.AppendLine($"- Shipping: standard ${PricingRules.StandardShipping:0.00} (3-5 business days), express ${PricingRules.ExpressShipping:0.00} (1-2 business days).");
            sb.AppendLine("- Returns: 30 days for unopened items in original packaging; defective items are replaced or refunded.");
            sb.AppendLine("- Payment: major cards and cash on delivery where available. Promo codes are validated at checkout.");
            sb.AppendLine("- Orders can be tracked from the customer's order history page.");
            sb.AppendLine($"CATALOG SUMMARY: {TotalProducts} products total, {InStockCount} currently in stock.");
            sb.AppendLine($"CATEGORIES: {string.Join(", ", Categories)}");
            sb.AppendLine("PRODUCTS (id | title | category | brand | price | compare-at | stock | rating | reviews | short description):");
            foreach (var p in Products.Take(maxProducts))
            {
                var compare = p.ComparePrice.HasValue ? $"${p.ComparePrice.Value:0.00}" : "-";
                sb.AppendLine(
                    $"{p.Id} | {p.Title} | {p.Category} | {p.Brand ?? "-"} | ${p.Price:0.00} | {compare} | stock {p.Stock} | {p.Rating:0.0}* | {p.ReviewCount} reviews | {p.Description}");
            }
            return sb.ToString();
        }
    }

    public interface IStoreSnapshotProvider
    {
        Task<StoreSnapshot> GetSnapshotAsync(CancellationToken ct = default);
    }

    public class StoreSnapshotProvider : IStoreSnapshotProvider
    {
        private readonly AppDbContext _context;

        public StoreSnapshotProvider(AppDbContext context) => _context = context;

        public async Task<StoreSnapshot> GetSnapshotAsync(CancellationToken ct = default)
        {
            var total = await _context.Products.AsNoTracking().CountAsync(p => !p.IsDeleted, ct);
            var inStock = await _context.Products.AsNoTracking().CountAsync(p => !p.IsDeleted && p.Stock > 0, ct);

            var categories = await _context.Categories
                .AsNoTracking()
                .OrderBy(c => c.Name)
                .Select(c => c.Name)
                .ToListAsync(ct);

            var products = await _context.Products
                .AsNoTracking()
                .Where(p => !p.IsDeleted)
                .OrderByDescending(p => p.Stock > 0)
                .ThenByDescending(p => (double)(p.Rating ?? 0m))
                .ThenBy(p => p.Id)
                .Take(120)
                .Select(p => new SnapshotProduct
                {
                    Id = p.Id,
                    Title = p.Title,
                    Description = p.Description.Length > 160 ? p.Description.Substring(0, 160) : p.Description,
                    Category = p.Category != null ? p.Category.Name : string.Empty,
                    Brand = p.Brand,
                    Sku = p.Sku,
                    Price = p.Price,
                    ComparePrice = p.ComparePrice,
                    Stock = p.Stock,
                    Rating = p.Rating ?? 0m,
                    ReviewCount = p.Reviews.Count
                })
                .ToListAsync(ct);

            return new StoreSnapshot
            {
                GeneratedAt = DateTime.UtcNow,
                TotalProducts = total,
                InStockCount = inStock,
                Categories = categories,
                Products = products
            };
        }
    }
}
