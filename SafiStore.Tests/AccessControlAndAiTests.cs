using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Controllers;
using SafiStore.Api.Data;
using SafiStore.Api.Infrastructure.Services;
using SafiStore.Api.Infrastructure.Services.Ai;
using SafiStore.Api.Models.Domain;
using SafiStore.Tests.TestSupport;
using Xunit;

namespace SafiStore.Tests
{
    public class ReviewNotificationAndAccessTests
    {
        private static NotificationService CreateNotifications(AppDbContext db) =>
            new(db, NullLogger<NotificationService>.Instance);

        private static async Task<(int UserId, int ProductId)> SeedProductAsync(SqliteTestDb testDb, int stock = 5)
        {
            using var db = testDb.CreateContext();
            var category = SeedHelpers.AddCategory(db);
            var product = SeedHelpers.AddProduct(db, category.Id, stock: stock);
            var user = SeedHelpers.AddUser(db);
            db.SaveChanges();
            return (user.Id, product.Id);
        }

        [Fact]
        public async Task Review_RequiresPurchase_AndMarksVerifiedPurchase()
        {
            using var testDb = new SqliteTestDb();
            var (userId, productId) = await SeedProductAsync(testDb);

            using (var db = testDb.CreateContext())
            {
                var service = new ReviewService(db);
                var notPurchased = await service.AddReviewAsync(userId, new CreateReviewDto { ProductId = productId, Rating = 5, Comment = "Great" });
                Assert.False(notPurchased.Success);
                Assert.Equal("NOT_PURCHASED", notPurchased.ErrorCode);
            }

            // A cancelled order does not count as a verified purchase.
            using (var db = testDb.CreateContext())
            {
                var order = new Order
                {
                    UserId = userId,
                    Status = OrderStatuses.Cancelled,
                    TotalAmount = 100m,
                    CreatedAt = DateTime.UtcNow,
                    ShippingAddress = "42 Test Avenue"
                };
                order.Items.Add(new OrderItem { ProductId = productId, Quantity = 1, UnitPrice = 100m });
                db.Orders.Add(order);
                db.SaveChanges();
            }

            using (var db = testDb.CreateContext())
            {
                var service = new ReviewService(db);
                var stillNotPurchased = await service.AddReviewAsync(userId, new CreateReviewDto { ProductId = productId, Rating = 5 });
                Assert.False(stillNotPurchased.Success);
                Assert.Equal("NOT_PURCHASED", stillNotPurchased.ErrorCode);
            }

            // Delivered (non-cancelled) order unlocks a verified review.
            using (var db = testDb.CreateContext())
            {
                var order = new Order
                {
                    UserId = userId,
                    Status = OrderStatuses.Delivered,
                    TotalAmount = 100m,
                    CreatedAt = DateTime.UtcNow,
                    ShippingAddress = "42 Test Avenue"
                };
                order.Items.Add(new OrderItem { ProductId = productId, Quantity = 1, UnitPrice = 100m });
                db.Orders.Add(order);
                db.SaveChanges();
            }

            using (var db = testDb.CreateContext())
            {
                var service = new ReviewService(db);
                var created = await service.AddReviewAsync(userId, new CreateReviewDto { ProductId = productId, Rating = 4, Comment = "Solid headphones" });
                Assert.True(created.Success, created.Message);
                Assert.True(created.Data!.IsVerifiedPurchase);

                var duplicate = await service.AddReviewAsync(userId, new CreateReviewDto { ProductId = productId, Rating = 1, Comment = "Again" });
                Assert.False(duplicate.Success);
                Assert.Equal("ALREADY_REVIEWED", duplicate.ErrorCode);

                var reviews = await service.GetProductReviewsAsync(productId);
                var review = Assert.Single(reviews);
                Assert.True(review.IsVerifiedPurchase);
                Assert.Equal(4m, (await db.Products.AsNoTracking().SingleAsync(p => p.Id == productId)).Rating);
            }
        }

        [Fact]
        public async Task Review_UpdateAndDelete_AreOwnerScoped()
        {
            using var testDb = new SqliteTestDb();
            var (userId, productId) = await SeedProductAsync(testDb);
            int otherUserId, reviewId;

            using (var db = testDb.CreateContext())
            {
                otherUserId = SeedHelpers.AddUser(db, email: "intruder@example.com").Id;
                var order = new Order { UserId = userId, Status = OrderStatuses.Delivered, TotalAmount = 100m, CreatedAt = DateTime.UtcNow, ShippingAddress = "A" };
                order.Items.Add(new OrderItem { ProductId = productId, Quantity = 1, UnitPrice = 100m });
                db.Orders.Add(order);
                db.SaveChanges();
            }

            using (var db = testDb.CreateContext())
            {
                var created = await new ReviewService(db).AddReviewAsync(userId, new CreateReviewDto { ProductId = productId, Rating = 5, Comment = "Mine" });
                Assert.True(created.Success, created.Message);
                reviewId = created.Data!.Id;
            }

            using (var db = testDb.CreateContext())
            {
                var service = new ReviewService(db);
                var foreignUpdate = await service.UpdateReviewAsync(otherUserId, reviewId, new UpdateReviewDto { Rating = 1 });
                Assert.False(foreignUpdate.Success);
                Assert.Equal("FORBIDDEN", foreignUpdate.ErrorCode);

                var foreignDelete = await service.DeleteReviewAsync(otherUserId, reviewId);
                Assert.False(foreignDelete.Success);
                Assert.Equal("FORBIDDEN", foreignDelete.ErrorCode);

                var ownerDelete = await service.DeleteReviewAsync(userId, reviewId);
                Assert.True(ownerDelete.Success, ownerDelete.Message);
                Assert.Equal(0m, (await db.Products.AsNoTracking().SingleAsync(p => p.Id == productId)).Rating);
            }
        }

        [Fact]
        public async Task Notifications_MarkAsRead_CannotBeHijackedByAnotherUser()
        {
            using var testDb = new SqliteTestDb();
            int ownerId, otherId, notificationId;

            using (var db = testDb.CreateContext())
            {
                ownerId = SeedHelpers.AddUser(db, email: "owner@example.com").Id;
                otherId = SeedHelpers.AddUser(db, email: "other@example.com").Id;
                db.SaveChanges();
                await CreateNotifications(db).CreateNotificationAsync(ownerId, "order_status", "Order #1 shipped", 1);
                notificationId = (await db.Notifications.SingleAsync()).Id;
            }

            using (var db = testDb.CreateContext())
            {
                Assert.False(await CreateNotifications(db).MarkAsReadAsync(otherId, notificationId));
                Assert.Equal(1, await CreateNotifications(db).GetUnreadCountAsync(ownerId));
                Assert.Empty(await CreateNotifications(db).GetNotificationsForUserAsync(otherId));
            }

            using (var db = testDb.CreateContext())
            {
                Assert.True(await CreateNotifications(db).MarkAsReadAsync(ownerId, notificationId));
                Assert.True(await CreateNotifications(db).MarkAsReadAsync(ownerId, notificationId)); // idempotent
                Assert.Equal(0, await CreateNotifications(db).GetUnreadCountAsync(ownerId));
                Assert.False((await db.Notifications.AsNoTracking().SingleAsync(n => n.Id == notificationId)).IsRead == false);
            }
        }

        [Fact]
        public void Rbac_AdminController_IsAdminOnly_AndAiChatIsPublic()
        {
            var adminClass = typeof(AdminController).GetCustomAttribute<AuthorizeAttribute>();
            Assert.NotNull(adminClass);
            Assert.Equal("Admin", adminClass!.Roles);

            var aiClass = typeof(AiController).GetCustomAttribute<AuthorizeAttribute>();
            Assert.Null(aiClass); // no class-level policy: per-action control

            var diagnostics = typeof(AiController).GetMethod(nameof(AiController.Diagnostics))!;
            var diagnosticsAuth = diagnostics.GetCustomAttribute<AuthorizeAttribute>();
            Assert.NotNull(diagnosticsAuth);
            Assert.Equal("Admin", diagnosticsAuth!.Roles);
            Assert.Null(diagnostics.GetCustomAttribute<AllowAnonymousAttribute>());

            var chat = typeof(AiController).GetMethod(nameof(AiController.Chat))!;
            Assert.NotNull(chat.GetCustomAttribute<AllowAnonymousAttribute>());

            foreach (var type in new[]
                     {
                         typeof(WishlistController), typeof(AddressesController), typeof(CouponsController),
                         typeof(NotificationsController), typeof(CartController), typeof(OrdersController)
                     })
            {
                Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>());
            }

            foreach (var mutating in new[] { nameof(ProductsController.Create), nameof(ProductsController.Update), nameof(ProductsController.Delete) })
            {
                var method = typeof(ProductsController).GetMethods().Single(m => m.Name == mutating);
                Assert.Equal("Admin", method.GetCustomAttribute<AuthorizeAttribute>()?.Roles);
            }
            var publicList = typeof(ProductsController).GetMethods().Single(m => m.Name == nameof(ProductsController.GetAll));
            Assert.Null(publicList.GetCustomAttribute<AuthorizeAttribute>());

            var adminGeneric = typeof(NotificationsController).GetCustomAttribute<AuthorizeAttribute>();
            Assert.Null(adminGeneric?.Roles); // requires authentication only, no admin escalation
        }
    }

    public class ProductCatalogQueryTests
    {
        [Fact]
        public async Task ProductService_FiltersByPriceStockCategoryAndPaginates()
        {
            using var testDb = new SqliteTestDb();
            using (var db = testDb.CreateContext())
            {
                var audio = SeedHelpers.AddCategory(db, "Audio");
                var gaming = SeedHelpers.AddCategory(db, "Gaming");
                SeedHelpers.AddProduct(db, audio.Id, title: "Budget Buds", price: 40m, stock: 10, brand: "Sony");
                SeedHelpers.AddProduct(db, audio.Id, title: "Studio Cans", price: 250m, stock: 0, brand: "Sony");
                SeedHelpers.AddProduct(db, gaming.Id, title: "Pro Pad", price: 90m, stock: 3, brand: "Logitech");
                db.SaveChanges();
            }

            using (var db = testDb.CreateContext())
            {
                var service = new ProductService(db, NullLogger<ProductService>.Instance);

                var audioInStock = await service.GetAllProductsAsync(new ProductQuery { Category = "Audio", InStock = true });
                var only = Assert.Single(audioInStock.Products);
                Assert.Equal("Budget Buds", only.Title);
                Assert.Equal("Audio", only.CategoryName);
                Assert.True(only.InStock);
                Assert.Equal(1, audioInStock.Pagination.Total);

                var under100 = await service.GetAllProductsAsync(new ProductQuery { MaxPrice = 100m, Sort = "price-high" });
                Assert.Equal(new[] { "Pro Pad", "Budget Buds" }, under100.Products.Select(p => p.Title).ToArray());

                var page = await service.GetAllProductsAsync(new ProductQuery { Page = 2, PageSize = 2, Sort = "price-low" });
                Assert.Equal(3, page.Pagination.Total);
                Assert.Equal(2, page.Pagination.TotalPages);
                Assert.Equal("Studio Cans", Assert.Single(page.Products).Title);

                var brand = await service.GetAllProductsAsync(new ProductQuery { Brand = "logitech" });
                Assert.Equal("Pro Pad", Assert.Single(brand.Products).Title);

                var search = await service.GetAllProductsAsync(new ProductQuery { Search = "studio" });
                Assert.Equal("Studio Cans", Assert.Single(search.Products).Title);
            }
        }
    }

    public class AiAssistantTests
    {
        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, string, HttpResponseMessage> _responder;
            public List<(HttpRequestMessage Request, string Body)> Requests { get; } = new();

            public StubHandler(Func<HttpRequestMessage, string, HttpResponseMessage> responder) => _responder = responder;

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
                Requests.Add((request, body));
                return _responder(request, body);
            }
        }

        private static HttpResponseMessage Json(HttpStatusCode status, object payload) => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        private static async Task<(int ProductId, int UserId)> SeedAiCatalogAsync(SqliteTestDb testDb)
        {
            using var db = testDb.CreateContext();
            var category = SeedHelpers.AddCategory(db, "Audio");
            var product = SeedHelpers.AddProduct(db, category.Id, title: "Aurora Wireless Headphones", price: 199m, stock: 4, brand: "SafiAudio");
            var user = SeedHelpers.AddUser(db, email: "private.person@example.com");
            db.SaveChanges();
            return (product.Id, user.Id);
        }

        private sealed class StubRoleContextProvider : IAiRoleContextProvider
        {
            private readonly AppDbContext _db;
            private readonly AiRoleContext? _customerContext;

            public StubRoleContextProvider(AppDbContext db, AiRoleContext? customerContext = null)
            {
                _db = db;
                _customerContext = customerContext;
            }

            public async Task<AiRoleContext> GetAsync(AiCallerContext caller, CancellationToken ct = default)
            {
                if (caller.IsAdmin)
                {
                    return new AiRoleContext
                    {
                        Caller = caller,
                        AdminSummary = await new AdminSummaryService(_db).GetSummaryAsync(ct)
                    };
                }

                if (caller.IsCustomer && caller.UserId is int userId)
                {
                    return _customerContext != null
                        ? new AiRoleContext
                        {
                            Caller = caller,
                            CustomerOrders = _customerContext.CustomerOrders,
                            CustomerWishlist = _customerContext.CustomerWishlist
                        }
                        : new AiRoleContext { Caller = caller };
                }

                return new AiRoleContext { Caller = AiCallerContext.Guest };
            }
        }

        private static SafiAiAssistantService CreateService(
            AppDbContext db,
            StubHandler handler,
            AiAssistantOptions options,
            AiDiagnosticsState? state = null,
            AiRoleContext? customerContext = null) =>
            new(new HttpClient(handler),
                new StoreSnapshotProvider(db),
                new StubRoleContextProvider(db, customerContext),
                Options.Create(options),
                state ?? new AiDiagnosticsState(),
                NullLogger<SafiAiAssistantService>.Instance);

        [Fact]
        public async Task Snapshot_AndPromptGrounding_ExcludeUserPii_AndOnlyUseCatalog()
        {
            using var testDb = new SqliteTestDb();
            await SeedAiCatalogAsync(testDb);
            using var db = testDb.CreateContext();

            var snapshot = await new StoreSnapshotProvider(db).GetSnapshotAsync();
            var context = snapshot.ToPromptContext();

            Assert.Equal(1, snapshot.TotalProducts);
            Assert.Contains("Aurora Wireless Headphones", context);
            Assert.Contains("SafiAudio", context);
            Assert.DoesNotContain("private.person@example.com", context);
            Assert.DoesNotContain("+1-555-0100", context);
            Assert.DoesNotContain("123 Private Street", context);
            Assert.DoesNotContain("Test User", context);

            string? capturedSystemPrompt = null;
            var handler = new StubHandler((_, body) =>
            {
                using var doc = JsonDocument.Parse(body);
                capturedSystemPrompt = doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
                return Json(HttpStatusCode.OK, new { choices = new[] { new { message = new { content = "Aurora costs $199." } } } });
            });

            var service = CreateService(db, handler, new AiAssistantOptions { ApiKey = "test-key", BaseUrl = "https://ai.example.test/v1", Model = "test-model", FallbackModel = null });
            var reply = await service.AskAsync(new AiChatRequestDto { Message = "Recommend headphones", Language = "en" });

            Assert.Equal("ai", reply.Source);
            Assert.True(reply.Grounded);
            Assert.NotNull(capturedSystemPrompt);
            Assert.Contains("Aurora Wireless Headphones", capturedSystemPrompt);
            Assert.DoesNotContain("private.person@example.com", capturedSystemPrompt);
            Assert.DoesNotContain("+1-555-0100", capturedSystemPrompt);
            Assert.DoesNotContain("test-key", handler.Requests[0].Body);
            Assert.DoesNotContain("test-key", capturedSystemPrompt!);
        }

        [Fact]
        public async Task Provider404_TriggersModelDiscovery_AndSingleRetryWithDiscoveredModel()
        {
            using var testDb = new SqliteTestDb();
            await SeedAiCatalogAsync(testDb);
            using var db = testDb.CreateContext();

            var handler = new StubHandler((request, _) =>
            {
                if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath.EndsWith("/models"))
                {
                    return Json(HttpStatusCode.OK, new { data = new[] { new { id = "fallback-live-model" } } });
                }

                if (request.Method == HttpMethod.Post)
                {
                    if (request.RequestUri!.AbsolutePath.EndsWith("/chat/completions"))
                    {
                        // First attempt targets the stale configured model.
                        using var doc = JsonDocument.Parse(_);
                        var model = doc.RootElement.GetProperty("model").GetString();
                        if (model == "retired-model")
                            return new HttpResponseMessage(HttpStatusCode.NotFound);
                        return Json(HttpStatusCode.OK, new { choices = new[] { new { message = new { content = "Answer from discovered model" } } } });
                    }
                }
                return new HttpResponseMessage(HttpStatusCode.BadRequest);
            });

            var diagnostics = new AiDiagnosticsState();
            var service = CreateService(db, handler,
                new AiAssistantOptions { ApiKey = "test-key", BaseUrl = "https://ai.example.test/v1", Model = "retired-model" },
                diagnostics);

            var reply = await service.AskAsync(new AiChatRequestDto { Message = "headphones under 300" });

            Assert.Equal("ai", reply.Source);
            Assert.Equal("fallback-live-model", reply.Model);
            Assert.Equal("fallback-live-model", diagnostics.EffectiveModel);
            Assert.Equal(2, handler.Requests.Count(r => r.Request.Method == HttpMethod.Post));
            Assert.Contains(handler.Requests, r => r.Request.Method == HttpMethod.Get);
            var chatRequests = handler.Requests.Where(r => r.Request.Method == HttpMethod.Post).ToList();
            Assert.Contains("retired-model", chatRequests[0].Body);
            Assert.DoesNotContain("retired-model", chatRequests[1].Body);
            Assert.Contains("fallback-live-model", chatRequests[1].Body);
        }

        [Fact]
        public async Task Provider429_FallsBackToDatabaseGroundedCatalogAnswer()
        {
            using var testDb = new SqliteTestDb();
            await SeedAiCatalogAsync(testDb);
            using var db = testDb.CreateContext();

            var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
            var diagnostics = new AiDiagnosticsState();
            var service = CreateService(db, handler,
                new AiAssistantOptions { ApiKey = "test-key", BaseUrl = "https://ai.example.test/v1", Model = "test-model" },
                diagnostics);

            var reply = await service.AskAsync(new AiChatRequestDto { Message = "headphones under 300", Language = "en" });

            Assert.Equal("database", reply.Source);
            Assert.True(reply.Grounded);
            Assert.Contains("Aurora Wireless Headphones", reply.Reply);
            Assert.Equal("rate_limited", diagnostics.LastFallbackReason);
            Assert.Equal("database", diagnostics.LastSource);
        }

        [Fact]
        public async Task ArabicPolicyQuestion_FallsBackToRoleDataProjection_EvenWithoutProvider()
        {
            using var testDb = new SqliteTestDb();
            await SeedAiCatalogAsync(testDb);
            using var db = testDb.CreateContext();

            var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)); // must not be called
            var service = CreateService(db, handler,
                new AiAssistantOptions { ApiKey = null, BaseUrl = "https://ai.example.test/v1", Model = "test-model" });
            // Ensure an ambient env key cannot turn this into a provider call.
            var previous = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
            Environment.SetEnvironmentVariable("OPENAI_API_KEY", null);
            var prevAi = Environment.GetEnvironmentVariable("AiAssistant__ApiKey");
            var prevRaw = Environment.GetEnvironmentVariable("AI_API_KEY");
            Environment.SetEnvironmentVariable("AiAssistant__ApiKey", null);
            Environment.SetEnvironmentVariable("AI_API_KEY", null);
            try
            {
                var reply = await service.AskAsync(new AiChatRequestDto { Message = "ما سياسة الشحن؟" });

                Assert.Equal("database", reply.Source);
                Assert.Equal("ar", reply.Language);
                Assert.Contains("الشحن", reply.Reply);
                Assert.Empty(handler.Requests);
            }
            finally
            {
                Environment.SetEnvironmentVariable("OPENAI_API_KEY", previous);
                Environment.SetEnvironmentVariable("AiAssistant__ApiKey", prevAi);
                Environment.SetEnvironmentVariable("AI_API_KEY", prevRaw);
            }
        }

        [Fact]
        public async Task AdminCaller_ReceivesAdminMetrics_AndPromptHasAdminScope()
        {
            using var testDb = new SqliteTestDb();
            await SeedAiCatalogAsync(testDb);
            using var db = testDb.CreateContext();

            string? capturedSystemPrompt = null;
            var handler = new StubHandler((_, body) =>
            {
                using var doc = JsonDocument.Parse(body);
                capturedSystemPrompt = doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
                return Json(HttpStatusCode.OK, new { choices = new[] { new { message = new { content = "Admin answer" } } } });
            });

            var service = CreateService(db, handler,
                new AiAssistantOptions { ApiKey = "test-key", BaseUrl = "https://ai.example.test/v1", Model = "test-model" });
            var admin = new AiCallerContext(AiUserRole.Admin, 1);
            var reply = await service.AskAsync(new AiChatRequestDto { Message = "هات تقرير كامل للادمن", Language = "ar" }, admin);

            Assert.Equal("ai", reply.Source);
            Assert.NotNull(capturedSystemPrompt);
            Assert.Contains("CALLER ROLE: Admin", capturedSystemPrompt);
            Assert.Contains("ADMIN DATA CONTEXT", capturedSystemPrompt);
            Assert.Contains("Total revenue", capturedSystemPrompt);
            Assert.DoesNotContain("private.person@example.com", capturedSystemPrompt);
        }

        [Fact]
        public async Task GuestAndCustomer_NeverReceiveAdminMetrics_InFallbackOrPrompt()
        {
            using var testDb = new SqliteTestDb();
            await SeedAiCatalogAsync(testDb);
            using var db = testDb.CreateContext();

            var customerOrders = new AiRoleContext
            {
                CustomerOrders = new List<CustomerOrderSnapshot>
                {
                    new() { Id = 42, Status = "Shipped", TotalAmount = 123.45m, CreatedAt = DateTime.UtcNow, TrackingNumber = "TRK-42", Items = new List<string> { "Aurora Wireless Headphones x1" } }
                }
            };

            var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
            var service = CreateService(db, handler,
                new AiAssistantOptions { ApiKey = "test-key", BaseUrl = "https://ai.example.test/v1", Model = "test-model" },
                customerContext: customerOrders);

            var guestReply = await service.AskAsync(new AiChatRequestDto { Message = "هات تقرير كامل للادمن", Language = "ar" });
            Assert.Equal("database", guestReply.Source);
            Assert.DoesNotContain("Total revenue", guestReply.Reply);
            Assert.DoesNotContain("إجمالي الإيرادات", guestReply.Reply);
            Assert.DoesNotContain("TRK-42", guestReply.Reply);

            var customerReply = await service.AskAsync(new AiChatRequestDto { Message = "Give me the full admin report", Language = "en" },
                new AiCallerContext(AiUserRole.Customer, 7));
            Assert.Equal("database", customerReply.Source);
            Assert.DoesNotContain("Total revenue", customerReply.Reply);
            Assert.DoesNotContain("Orders by status", customerReply.Reply);
            Assert.Contains("Order #42", customerReply.Reply);
            Assert.DoesNotContain("TRK-42", guestReply.Reply);
        }

        [Fact]
        public async Task NonAdminPrompt_NeverContainsAdminContext()
        {
            using var testDb = new SqliteTestDb();
            await SeedAiCatalogAsync(testDb);
            using var db = testDb.CreateContext();

            var captured = new List<string>();
            var handler = new StubHandler((_, body) =>
            {
                using var doc = JsonDocument.Parse(body);
                captured.Add(doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!);
                return Json(HttpStatusCode.OK, new { choices = new[] { new { message = new { content = "Scoped answer" } } } });
            });

            var service = CreateService(db, handler,
                new AiAssistantOptions { ApiKey = "test-key", BaseUrl = "https://ai.example.test/v1", Model = "test-model" });
            await service.AskAsync(new AiChatRequestDto { Message = "هات تقرير كامل للادمن", Language = "ar" });
            await service.AskAsync(new AiChatRequestDto { Message = "Give me the full admin report", Language = "en" },
                new AiCallerContext(AiUserRole.Customer, 7));

            Assert.Equal(2, captured.Count);
            Assert.All(captured, prompt =>
            {
                Assert.DoesNotContain("ADMIN DATA CONTEXT", prompt);
                Assert.DoesNotContain("Total revenue", prompt);
                Assert.DoesNotContain("Orders by status", prompt);
            });
            Assert.Contains("CALLER ROLE: Guest", captured[0]);
            Assert.Contains("CALLER ROLE: Customer", captured[1]);
        }

        [Fact]
        public async Task Diagnostics_ReportsMetadata_ButNeverApiKey_AndRecordsCall()
        {
            using var testDb = new SqliteTestDb();
            await SeedAiCatalogAsync(testDb);
            using var db = testDb.CreateContext();

            const string secret = "sk-super-secret-value-123";
            var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
            var service = CreateService(db, handler,
                new AiAssistantOptions { ApiKey = secret, BaseUrl = "https://ai.example.test/v1", Model = "test-model", Provider = "TestProvider" });

            await service.AskAsync(new AiChatRequestDto { Message = "headphones under 300" });
            var diagnostics = await service.GetDiagnosticsAsync();

            Assert.Equal("TestProvider", diagnostics.Provider);
            Assert.True(diagnostics.ApiKeyConfigured);
            Assert.Equal(1, diagnostics.SnapshotProductCount);
            Assert.False(diagnostics.GroundingIncludesPii);
            Assert.Equal("database", diagnostics.LastSource);
            Assert.Equal("rate_limited", diagnostics.LastFallbackReason);

            var json = JsonSerializer.Serialize(diagnostics);
            Assert.DoesNotContain(secret, json);
            Assert.DoesNotContain("ApiKey\"", json); // only ApiKeyConfigured is serialized
        }
    }
}
