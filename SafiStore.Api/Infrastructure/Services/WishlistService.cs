using Microsoft.EntityFrameworkCore;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Data;
using SafiStore.Api.Models.Domain;

namespace SafiStore.Api.Infrastructure.Services
{
    public interface IWishlistService
    {
        Task<List<WishlistItemDto>> GetAsync(int userId, CancellationToken ct = default);
        Task<ServiceResult<WishlistItemDto>> AddAsync(int userId, int productId, CancellationToken ct = default);
        Task<ServiceResult<bool>> RemoveAsync(int userId, int productId, CancellationToken ct = default);
    }

    /// <summary>Server-backed wishlist. Every query is scoped by userId.</summary>
    public class WishlistService : IWishlistService
    {
        private readonly AppDbContext _context;

        public WishlistService(AppDbContext context) => _context = context;

        public async Task<List<WishlistItemDto>> GetAsync(int userId, CancellationToken ct = default)
        {
            return await _context.WishlistItems
                .AsNoTracking()
                .Where(w => w.UserId == userId && !w.Product.IsDeleted)
                .OrderByDescending(w => w.AddedAt)
                .Select(w => new WishlistItemDto
                {
                    Id = w.Id,
                    ProductId = w.ProductId,
                    ProductTitle = w.Product.Title,
                    ProductImage = w.Product.ImageUrl ?? string.Empty,
                    Price = w.Product.Price,
                    ComparePrice = w.Product.ComparePrice,
                    Stock = w.Product.Stock,
                    AddedAt = w.AddedAt
                })
                .ToListAsync(ct);
        }

        public async Task<ServiceResult<WishlistItemDto>> AddAsync(int userId, int productId, CancellationToken ct = default)
        {
            if (productId <= 0)
                return ServiceResult<WishlistItemDto>.Fail("INVALID_PRODUCT", "Invalid product ID.");

            var product = await _context.Products
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == productId && !p.IsDeleted, ct);
            if (product == null)
                return ServiceResult<WishlistItemDto>.Fail("PRODUCT_NOT_FOUND", "Product not found.");

            var existing = await _context.WishlistItems
                .AsNoTracking()
                .FirstOrDefaultAsync(w => w.UserId == userId && w.ProductId == productId, ct);
            if (existing != null)
                return ServiceResult<WishlistItemDto>.SuccessResult(Map(existing, product), "Product already in wishlist");

            var item = new WishlistItem
            {
                UserId = userId,
                ProductId = productId,
                AddedAt = DateTime.UtcNow
            };
            _context.WishlistItems.Add(item);
            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Concurrent add hit the unique (UserId, ProductId) index: return the existing row.
                _context.ChangeTracker.Clear();
                var concurrent = await _context.WishlistItems
                    .AsNoTracking()
                    .FirstOrDefaultAsync(w => w.UserId == userId && w.ProductId == productId, ct);
                if (concurrent == null)
                    return ServiceResult<WishlistItemDto>.Fail("WISHLIST_FAILED", "Unable to update wishlist.");
                return ServiceResult<WishlistItemDto>.SuccessResult(Map(concurrent, product), "Product already in wishlist");
            }

            return ServiceResult<WishlistItemDto>.SuccessResult(Map(item, product), "Added to wishlist");
        }

        public async Task<ServiceResult<bool>> RemoveAsync(int userId, int productId, CancellationToken ct = default)
        {
            var item = await _context.WishlistItems
                .FirstOrDefaultAsync(w => w.UserId == userId && w.ProductId == productId, ct);
            if (item == null)
                return ServiceResult<bool>.SuccessResult(true, "Removed from wishlist");

            _context.WishlistItems.Remove(item);
            await _context.SaveChangesAsync(ct);
            return ServiceResult<bool>.SuccessResult(true, "Removed from wishlist");
        }

        private static WishlistItemDto Map(WishlistItem w, Product p) => new()
        {
            Id = w.Id,
            ProductId = w.ProductId,
            ProductTitle = p.Title,
            ProductImage = p.ImageUrl ?? string.Empty,
            Price = p.Price,
            ComparePrice = p.ComparePrice,
            Stock = p.Stock,
            AddedAt = w.AddedAt
        };
    }
}
