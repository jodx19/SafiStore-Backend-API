using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Common.Extensions;
using SafiStore.Api.Infrastructure.Services;

namespace SafiStore.Api.Controllers
{
    [ApiController]
    [Route("api/v1/notifications")]
    [Authorize]
    public class NotificationsController : ControllerBase
    {
        private readonly INotificationService _notificationService;

        public NotificationsController(INotificationService notificationService)
        {
            _notificationService = notificationService;
        }

        [HttpGet]
        public async Task<ActionResult<ApiResponse<object>>> GetNotifications()
        {
            var userId = User.GetUserIdOrThrow();
            var notifications = await _notificationService.GetNotificationsForUserAsync(userId);
            var unreadCount = await _notificationService.GetUnreadCountAsync(userId);

            var payload = new
            {
                notifications = notifications.Select(n => new
                {
                    n.Id,
                    n.Type,
                    n.Message,
                    n.RelatedOrderId,
                    n.IsRead,
                    n.CreatedAt
                }),
                unreadCount
            };

            return Ok(ApiResponse<object>.Ok(payload, "Notifications retrieved"));
        }

        [HttpPost("{id:int}/read")]
        public async Task<ActionResult<ApiResponse<object>>> MarkAsRead(int id)
        {
            var userId = User.GetUserIdOrThrow();
            var found = await _notificationService.MarkAsReadAsync(userId, id);
            if (!found)
                return NotFound(ApiResponse<object>.Error("NOT_FOUND", "Notification not found."));

            return Ok(ApiResponse<object>.Ok(null, "Notification marked as read"));
        }

        [HttpPost("read-all")]
        public async Task<ActionResult<ApiResponse<object>>> MarkAllAsRead()
        {
            var userId = User.GetUserIdOrThrow();
            await _notificationService.MarkAllAsReadAsync(userId);
            return Ok(ApiResponse<object>.Ok(null, "All notifications marked as read"));
        }
    }
}
