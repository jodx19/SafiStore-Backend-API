using SafiStore.Api.Application.DTOs;

namespace SafiStore.Api.Infrastructure.Services
{
    /// <summary>Catalog operations. All reads are DTO projections (no tracked entities leak out).</summary>
    public interface IProductService
    {
        Task<PagedResult<ProductDto>> GetAllProductsAsync(ProductQuery query, CancellationToken ct = default);
        Task<ProductDto?> GetProductByIdAsync(int id, CancellationToken ct = default);
        Task<List<CategoryDto>> GetCategoriesAsync(CancellationToken ct = default);
        Task<ServiceResult<ProductDto>> CreateProductAsync(CreateProductDto dto, CancellationToken ct = default);
        Task<ServiceResult<ProductDto>> UpdateProductAsync(int id, UpdateProductDto dto, CancellationToken ct = default);
        Task<ServiceResult<bool>> DeleteProductAsync(int id, CancellationToken ct = default);
        Task RecalculateRatingAsync(int productId, CancellationToken ct = default);
    }
}
