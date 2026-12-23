using SafiStore.Api.Application.DTOs;

namespace SafiStore.Api.Infrastructure.Services
{
    public interface IOrderService
    {
        /// <summary>
        /// Creates an order for the authenticated user from their cart (or direct lines),
        /// snapshotting prices, consuming a coupon and decrementing stock atomically.
        /// </summary>
        Task<ServiceResult<int>> CreateOrderAsync(int userId, CreateOrderDto dto, CancellationToken ct = default);

        Task<OrderDto?> GetOrderByIdAsync(int id, CancellationToken ct = default);
        Task<List<OrderDto>> GetOrdersForUserAsync(int userId, CancellationToken ct = default);
        Task<(List<OrderDto> Orders, int Total)> GetAllOrdersAsync(int page = 1, int pageSize = 20, string? status = null, CancellationToken ct = default);
        Task<ServiceResult<OrderDto>> UpdateOrderStatusAsync(int orderId, string status, CancellationToken ct = default);
        Task<ServiceResult<OrderDto>> CancelOrderByCustomerAsync(int userId, int orderId, CancellationToken ct = default);
    }
}
