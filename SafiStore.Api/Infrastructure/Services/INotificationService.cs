using System.Collections.Generic;
using System.Threading.Tasks;
using SafiStore.Api.Models.Domain;

namespace SafiStore.Api.Infrastructure.Services
{
    public interface INotificationService
    {
        Task CreateNotificationAsync(int userId, string type, string message, int? orderId = null);
        Task<List<Notification>> GetNotificationsForUserAsync(int userId);
        Task<int> GetUnreadCountAsync(int userId);

        /// <summary>Marks a notification read only when it belongs to <paramref name="userId"/>.</summary>
        Task<bool> MarkAsReadAsync(int userId, int notificationId);

        Task MarkAllAsReadAsync(int userId);
    }
}
