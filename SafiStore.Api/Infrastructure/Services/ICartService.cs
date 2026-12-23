using SafiStore.Api.Application.DTOs;

namespace SafiStore.Api.Infrastructure.Services
{
    public interface ICartService
    {
        Task<CartDto> GetCartAsync(int userId, CancellationToken ct = default);
        Task<ServiceResult<CartItemDto>> AddToCartAsync(int userId, int productId, int quantity, CancellationToken ct = default);
        Task<ServiceResult<CartItemDto>> UpdateCartItemAsync(int userId, int cartItemId, int quantity, CancellationToken ct = default);
        Task<ServiceResult<bool>> RemoveFromCartAsync(int userId, int cartItemId, CancellationToken ct = default);
        Task<ServiceResult<bool>> ClearCartAsync(int userId, CancellationToken ct = default);
    }
}
