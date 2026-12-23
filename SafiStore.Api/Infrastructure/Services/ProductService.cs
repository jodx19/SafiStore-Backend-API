using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Common.Extensions;
using SafiStore.Api.Data;
using SafiStore.Api.Models.Domain;

namespace SafiStore.Api.Infrastructure.Services
{
    /// <summary>
    /// Catalog service: server-side filtering, sorting, pagination and clean DTO projection.
    /// </summary>
    public class ProductService : IProductService
    {
        private static readonly string[] AllowedSorts =
        {
            "featured", "price-low", "price-high", "rating", "newest", "title"
        };

        private readonly AppDbContext _context;
        private readonly ILogger<ProductService> _logger;

        public ProductService(AppDbContext context, ILogger<ProductService> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task<PagedResult<ProductDto>> GetAllProductsAsync(ProductQuery query, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var thirtyDaysAgo = now.AddDays(-30);

            IQueryable<Product> products = _context.Products
                .AsNoTracking()
                .Where(p => !p.IsDeleted);

            if (!string.IsNullOrWhiteSpace(query.Category) && !query.Category.Equals("All", StringComparison.OrdinalIgnoreCase))
            {
                var category = query.Category.Trim().ToLower();
                if (int.TryParse(category, out var categoryId))
                {
                    products = products.Where(p => p.CategoryId == categoryId);
                }
                else
                {
                    products = products.Where(p => p.Category != null && p.Category.Name.ToLower() == category);
                }
            }

            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var pattern = "%" + EscapeLike(query.Search.Trim().ToLower()) + "%";
                products = products.Where(p =>
                    EF.Functions.Like(p.Title.ToLower(), pattern, "\\") ||
                    EF.Functions.Like(p.Description.ToLower(), pattern, "\\") ||
                    (p.Brand != null && EF.Functions.Like(p.Brand.ToLower(), pattern, "\\")) ||
                    (p.Sku != null && EF.Functions.Like(p.Sku.ToLower(), pattern, "\\")));
            }

            if (!string.IsNullOrWhiteSpace(query.Brand))
            {
                var brand = query.Brand.Trim().ToLower();
                products = products.Where(p => p.Brand != null && p.Brand.ToLower() == brand);
            }

            if (query.MinPrice.HasValue)
                products = products.Where(p => p.Price >= query.MinPrice.Value);

            if (query.MaxPrice.HasValue)
                products = products.Where(p => p.Price <= query.MaxPrice.Value);

            if (query.InStock == true)
                products = products.Where(p => p.Stock > 0);

            var total = await products.CountAsync(ct);

            var sort = (query.Sort ?? "featured").Trim().ToLowerInvariant();
            if (!AllowedSorts.Contains(sort)) sort = "featured";

            products = sort switch
            {
                // Decimal casts keep ordering portable across relational providers (SQLite cannot ORDER BY decimal).
                "price-low" => products.OrderBy(p => (double)p.Price).ThenBy(p => p.Id),
                "price-high" => products.OrderByDescending(p => (double)p.Price).ThenBy(p => p.Id),
                "rating" => products.OrderByDescending(p => (double)(p.Rating ?? 0m)).ThenByDescending(p => p.Reviews.Count).ThenBy(p => p.Id),
                "newest" => products.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id),
                "title" => products.OrderBy(p => p.Title),
                _ => products
                    .OrderByDescending(p => p.Stock > 0)
                    .ThenByDescending(p => (double)(p.Rating ?? 0m))
                    .ThenByDescending(p => p.CreatedAt)
                    .ThenBy(p => p.Id)
            };

            var items = await products
                .Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize)
                .Select(p => new ProductDto
                {
                    Id = p.Id,
                    Title = p.Title,
                    Description = p.Description,
                    Sku = p.Sku,
                    Brand = p.Brand,
                    Price = p.Price,
                    Stock = p.Stock,
                    CategoryId = p.CategoryId,
                    CategoryName = p.Category != null ? p.Category.Name : string.Empty,
                    ImageUrl = p.ImageUrl,
                    Images = p.ImageUrl != null ? new List<string> { p.ImageUrl } : new List<string>(),
                    Rating = p.Rating ?? 0m,
                    ReviewCount = p.Reviews.Count,
                    CreatedAt = p.CreatedAt,
                    UpdatedAt = p.UpdatedAt,
                    ComparePrice = p.ComparePrice,
                    IsNew = p.CreatedAt >= thirtyDaysAgo,
                    IsSale = p.ComparePrice != null && p.ComparePrice > p.Price,
                    InStock = p.Stock > 0,
                    Variants = p.Variants
                        .Where(v => v.IsActive)
                        .OrderBy(v => v.Id)
                        .Select(v => new ProductVariantDto
                        {
                            Id = v.Id,
                            Name = v.Name,
                            Sku = v.Sku,
                            Price = v.Price,
                            Stock = v.Stock
                        })
                        .ToList()
                })
                .ToListAsync(ct);

            return new PagedResult<ProductDto>
            {
                Products = items,
                Pagination = new PaginationDto
                {
                    Page = query.Page,
                    PageSize = query.PageSize,
                    Total = total,
                    TotalPages = total == 0 ? 0 : (int)Math.Ceiling((double)total / query.PageSize)
                }
            };
        }

        public async Task<ProductDto?> GetProductByIdAsync(int id, CancellationToken ct = default)
        {
            var thirtyDaysAgo = DateTime.UtcNow.AddDays(-30);

            var dto = await _context.Products
                .AsNoTracking()
                .Where(p => p.Id == id && !p.IsDeleted)
                .Select(p => new ProductDto
                {
                    Id = p.Id,
                    Title = p.Title,
                    Description = p.Description,
                    Sku = p.Sku,
                    Brand = p.Brand,
                    Price = p.Price,
                    Stock = p.Stock,
                    CategoryId = p.CategoryId,
                    CategoryName = p.Category != null ? p.Category.Name : string.Empty,
                    ImageUrl = p.ImageUrl,
                    Images = p.ImageUrl != null ? new List<string> { p.ImageUrl } : new List<string>(),
                    Rating = p.Rating ?? 0m,
                    ReviewCount = p.Reviews.Count,
                    CreatedAt = p.CreatedAt,
                    UpdatedAt = p.UpdatedAt,
                    ComparePrice = p.ComparePrice,
                    IsNew = p.CreatedAt >= thirtyDaysAgo,
                    IsSale = p.ComparePrice != null && p.ComparePrice > p.Price,
                    InStock = p.Stock > 0,
                    Variants = p.Variants
                        .Where(v => v.IsActive)
                        .OrderBy(v => v.Id)
                        .Select(v => new ProductVariantDto
                        {
                            Id = v.Id,
                            Name = v.Name,
                            Sku = v.Sku,
                            Price = v.Price,
                            Stock = v.Stock
                        })
                        .ToList()
                })
                .FirstOrDefaultAsync(ct);

            return dto;
        }

        public async Task<List<CategoryDto>> GetCategoriesAsync(CancellationToken ct = default)
        {
            return await _context.Categories
                .AsNoTracking()
                .OrderBy(c => c.Name)
                .Select(c => new CategoryDto { Id = c.Id, Name = c.Name })
                .ToListAsync(ct);
        }

        public async Task<ServiceResult<ProductDto>> CreateProductAsync(CreateProductDto dto, CancellationToken ct = default)
        {
            var category = await _context.Categories.FindAsync(new object[] { dto.CategoryId }, ct);
            if (category == null)
                return ServiceResult<ProductDto>.Fail("INVALID_CATEGORY", "Invalid category ID");

            var title = dto.Title.Trim();
            if (await _context.Products.AnyAsync(p => !p.IsDeleted && p.CategoryId == dto.CategoryId && p.Title == title, ct))
                return ServiceResult<ProductDto>.Fail("PRODUCT_TITLE_EXISTS", "A product with the same title already exists in this category");

            var sku = string.IsNullOrWhiteSpace(dto.Sku)
                ? await GenerateSkuAsync(dto.CategoryId, title, null, ct)
                : dto.Sku.Trim().ToUpperInvariant();

            if (await _context.Products.AnyAsync(p => p.Sku == sku && !p.IsDeleted, ct))
                return ServiceResult<ProductDto>.Fail("SKU_EXISTS", "A product with this SKU already exists");

            var now = DateTime.UtcNow;
            var product = new Product
            {
                Title = title,
                Description = dto.Description.Trim(),
                Price = PricingRules.RoundMoney(dto.Price),
                Stock = dto.Stock,
                CategoryId = dto.CategoryId,
                Sku = sku,
                Brand = string.IsNullOrWhiteSpace(dto.Brand) ? null : dto.Brand.Trim(),
                ImageUrl = string.IsNullOrWhiteSpace(dto.ImageUrl) ? null : dto.ImageUrl.Trim(),
                ComparePrice = dto.ComparePrice.HasValue ? PricingRules.RoundMoney(dto.ComparePrice.Value) : null,
                CreatedAt = now,
                UpdatedAt = now
            };

            var variantError = AddVariants(product, dto.Variants, sku);
            if (variantError != null)
                return ServiceResult<ProductDto>.Fail("INVALID_VARIANT", variantError);

            _context.Products.Add(product);
            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException dbEx) when (dbEx.IsUniqueConstraintViolation())
            {
                return ServiceResult<ProductDto>.Fail("SKU_EXISTS", "A product with this SKU already exists");
            }

            var created = await GetProductByIdAsync(product.Id, ct);
            return ServiceResult<ProductDto>.SuccessResult(created!, "Product created successfully");
        }

        public async Task<ServiceResult<ProductDto>> UpdateProductAsync(int id, UpdateProductDto dto, CancellationToken ct = default)
        {
            var product = await _context.Products
                .Include(p => p.Variants)
                .FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted, ct);

            if (product == null)
                return ServiceResult<ProductDto>.Fail("NOT_FOUND", "Product not found");

            if (!string.IsNullOrWhiteSpace(dto.Title)) product.Title = dto.Title.Trim();
            if (!string.IsNullOrWhiteSpace(dto.Description)) product.Description = dto.Description.Trim();
            if (dto.Price.HasValue) product.Price = PricingRules.RoundMoney(dto.Price.Value);
            if (dto.Stock.HasValue) product.Stock = dto.Stock.Value;
            if (dto.Brand != null) product.Brand = string.IsNullOrWhiteSpace(dto.Brand) ? null : dto.Brand.Trim();
            if (dto.ImageUrl != null) product.ImageUrl = string.IsNullOrWhiteSpace(dto.ImageUrl) ? null : dto.ImageUrl.Trim();
            if (dto.ComparePrice.HasValue) product.ComparePrice = PricingRules.RoundMoney(dto.ComparePrice.Value);
            if (!string.IsNullOrWhiteSpace(dto.Sku))
            {
                var sku = dto.Sku.Trim().ToUpperInvariant();
                if (await _context.Products.AnyAsync(p => p.Sku == sku && p.Id != id && !p.IsDeleted, ct))
                    return ServiceResult<ProductDto>.Fail("SKU_EXISTS", "A product with this SKU already exists");
                product.Sku = sku;
            }

            if (dto.CategoryId.HasValue && dto.CategoryId.Value != product.CategoryId)
            {
                if (!await _context.Categories.AnyAsync(c => c.Id == dto.CategoryId.Value, ct))
                    return ServiceResult<ProductDto>.Fail("INVALID_CATEGORY", "Invalid category ID");
                product.CategoryId = dto.CategoryId.Value;
            }

            if (dto.Variants != null)
            {
                var variantError = AddVariants(product, dto.Variants, product.Sku ?? "SKU", replaceExisting: true);
                if (variantError != null)
                    return ServiceResult<ProductDto>.Fail("INVALID_VARIANT", variantError);
            }

            product.UpdatedAt = DateTime.UtcNow;

            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                return ServiceResult<ProductDto>.Fail("CONCURRENCY_CONFLICT", "The product was modified by another request. Reload and try again.");
            }
            catch (DbUpdateException dbEx) when (dbEx.IsUniqueConstraintViolation())
            {
                return ServiceResult<ProductDto>.Fail("SKU_EXISTS", "A product or variant with this SKU already exists");
            }

            var updated = await GetProductByIdAsync(product.Id, ct);
            return ServiceResult<ProductDto>.SuccessResult(updated!, "Product updated successfully");
        }

        public async Task<ServiceResult<bool>> DeleteProductAsync(int id, CancellationToken ct = default)
        {
            var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted, ct);
            if (product == null)
                return ServiceResult<bool>.Fail("NOT_FOUND", "Product not found");

            product.IsDeleted = true;
            product.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            _logger.LogInformation("Product {ProductId} soft-deleted", id);
            return ServiceResult<bool>.SuccessResult(true, "Product deleted successfully");
        }

        public async Task RecalculateRatingAsync(int productId, CancellationToken ct = default)
        {
            var average = await _context.Reviews
                .Where(r => r.ProductId == productId)
                .Select(r => (decimal?)r.Rating)
                .AverageAsync(ct) ?? 0m;

            var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == productId, ct);
            if (product == null) return;

            product.Rating = Math.Round(average, 2, MidpointRounding.AwayFromZero);
            product.UpdatedAt = DateTime.UtcNow;
            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                _logger.LogWarning(ex, "Rating recalculation skipped due to concurrency for product {ProductId}", productId);
                _context.ChangeTracker.Clear();
            }
        }

        private static string? AddVariants(Product product, List<ProductVariantInputDto>? variants, string baseSku, bool replaceExisting = false)
        {
            if (variants == null) return null;

            if (replaceExisting)
                product.Variants.Clear();

            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < variants.Count; i++)
            {
                var input = variants[i];
                var name = input.Name?.Trim() ?? string.Empty;
                if (name.Length < 1 || name.Length > 120)
                    return "Variant name is required (max 120 characters).";
                if (input.Price <= 0)
                    return "Variant price must be greater than zero.";
                if (input.Stock < 0)
                    return "Variant stock cannot be negative.";
                if (!seenNames.Add(name))
                    return "Duplicate variant name.";

                var sku = string.IsNullOrWhiteSpace(input.Sku)
                    ? $"{baseSku}-V{i + 1}"
                    : input.Sku.Trim().ToUpperInvariant();

                product.Variants.Add(new ProductVariant
                {
                    Name = name,
                    Sku = sku,
                    Price = PricingRules.RoundMoney(input.Price),
                    Stock = input.Stock,
                    IsActive = true
                });
            }
            return null;
        }

        private async Task<string> GenerateSkuAsync(int categoryId, string title, int? ignoreProductId, CancellationToken ct)
        {
            var slug = Regex.Replace(title.ToUpperInvariant(), "[^A-Z0-9]+", "-").Trim('-');
            if (slug.Length > 10) slug = slug[..10].Trim('-');
            if (slug.Length == 0) slug = "ITEM";

            var baseSku = $"SAF-{categoryId:D2}-{slug}";
            var sku = baseSku;
            var counter = 2;
            while (await _context.Products.AnyAsync(p => p.Sku == sku && (ignoreProductId == null || p.Id != ignoreProductId), ct))
            {
                sku = $"{baseSku}-{counter++}";
            }
            return sku;
        }

        private static string EscapeLike(string input) =>
            input.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
    }
}
