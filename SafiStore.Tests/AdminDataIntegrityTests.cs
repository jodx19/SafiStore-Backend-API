using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Data;
using SafiStore.Api.Infrastructure.Services;
using SafiStore.Api.Models.Domain;
using SafiStore.Tests.TestSupport;
using Xunit;

namespace SafiStore.Tests
{
    public class AdminDataIntegrityTests
    {
        private static OrderService CreateOrderService(AppDbContext db) =>
            new(db,
                NullLogger<OrderService>.Instance,
                new NotificationService(db, NullLogger<NotificationService>.Instance),
                new CouponService(db));

        [Fact]
        public void OrderStatuses_TreatsLegacyConfirmedAsPending()
        {
            Assert.Equal(OrderStatuses.Pending, OrderStatuses.Normalize("confirmed"));
            Assert.Equal(OrderStatuses.Pending, OrderStatuses.Normalize(" confirmed "));
            Assert.True(OrderStatuses.CanTransition("confirmed", OrderStatuses.Processing));
            Assert.True(OrderStatuses.CanTransition("confirmed", OrderStatuses.Cancelled));
            Assert.False(OrderStatuses.CanTransition("confirmed", OrderStatuses.Delivered));
            Assert.False(OrderStatuses.IsTerminal("confirmed"));
        }

        [Fact]
        public async Task LegacyConfirmedOrder_IsReportedAsPending_Filterable_AndCanAdvance()
        {
            using var testDb = new SqliteTestDb();
            int userId, orderId;

            using (var setup = testDb.CreateContext())
            {
                var category = SeedHelpers.AddCategory(setup, "Audio");
                var product = SeedHelpers.AddProduct(setup, category.Id, title: "Legacy Keyboard", price: 50m, stock: 10);
                var user = SeedHelpers.AddUser(setup, email: "legacy@example.com");
                setup.SaveChanges();

                var created = await CreateOrderService(setup).CreateOrderAsync(user.Id, new CreateOrderDto
                {
                    Items = new List<OrderItemInputDto> { new() { ProductId = product.Id, Quantity = 1 } },
                    ShippingAddress = "42 Test Avenue",
                    City = "Cairo",
                    Country = "Egypt",
                    PostalCode = "11511",
                    ShippingMethod = "standard",
                    PaymentMethod = "card"
                });
                Assert.True(created.Success, created.Message);
                userId = user.Id;
                orderId = created.Data;

                await setup.Database.ExecuteSqlRawAsync(
                    "UPDATE Orders SET Status = 'confirmed' WHERE Id = {0}", orderId);
            }

            using (var db = testDb.CreateContext())
            {
                var service = CreateOrderService(db);

                var pending = await service.GetAllOrdersAsync(1, 20, "Pending");
                Assert.Equal(1, pending.Total);
                Assert.Equal(OrderStatuses.Pending, pending.Orders.Single().Status);

                var legacyFilter = await service.GetAllOrdersAsync(1, 20, "confirmed");
                Assert.Equal(1, legacyFilter.Total);
                Assert.Equal(OrderStatuses.Pending, legacyFilter.Orders.Single().Status);

                var direct = await service.GetOrderByIdAsync(orderId);
                Assert.NotNull(direct);
                Assert.Equal(OrderStatuses.Pending, direct!.Status);

                var mine = await service.GetOrdersForUserAsync(userId);
                Assert.Equal(OrderStatuses.Pending, mine.Single().Status);

                var summary = await new AdminSummaryService(db).GetSummaryAsync();
                Assert.Equal(1, summary.PendingOrders);
                var pendingCount = Assert.Single(summary.OrdersByStatus, s => s.Status == OrderStatuses.Pending);
                Assert.Equal(1, pendingCount.Count);
                Assert.DoesNotContain(summary.OrdersByStatus, s => s.Status == OrderStatuses.LegacyConfirmed);

                var moved = await service.UpdateOrderStatusAsync(orderId, OrderStatuses.Processing);
                Assert.True(moved.Success, moved.Message);
                Assert.Equal(OrderStatuses.Processing, moved.Data!.Status);
            }

            using (var verify = testDb.CreateContext())
            {
                var row = await verify.Orders.SingleAsync(o => o.Id == orderId);
                Assert.Equal(OrderStatuses.Processing, row.Status);

                var service = CreateOrderService(verify);
                Assert.Equal(0, (await service.GetAllOrdersAsync(1, 20, "Pending")).Total);
                Assert.Equal(1, (await service.GetAllOrdersAsync(1, 20, "Processing")).Total);
            }
        }

        [Fact]
        public async Task UserService_GetAllUsersAsync_IncludesRole()
        {
            using var testDb = new SqliteTestDb();
            using var db = testDb.CreateContext();
            SeedHelpers.AddUser(db, email: "admin@example.com", role: "Admin");
            SeedHelpers.AddUser(db, email: "customer@example.com", role: "Customer");

            var (users, total) = await new UserService(db).GetAllUsersAsync(1, 20);

            Assert.Equal(2, total);
            Assert.Equal("Admin", users.Single(u => u.Email == "admin@example.com").Role);
            Assert.Equal("Customer", users.Single(u => u.Email == "customer@example.com").Role);
        }

        [Fact]
        public async Task AddressService_SetDefaultAsync_SwitchesTheDefaultAddress()
        {
            using var testDb = new SqliteTestDb();
            using var db = testDb.CreateContext();
            var user = SeedHelpers.AddUser(db, email: "addresses@example.com");
            SeedHelpers.AddUser(db, email: "other@example.com");
            var service = new AddressService(db);

            SaveAddressDto Dto(string label) => new()
            {
                Label = label,
                FullName = "Test User",
                PhoneNumber = "+1-555-0100",
                Line1 = $"1 {label} Street",
                City = "Cairo",
                Country = "Egypt",
                PostalCode = "11511"
            };

            var first = await service.CreateAsync(user.Id, Dto("Home"));
            Assert.True(first.Success, first.Message);
            Assert.True(first.Data!.IsDefault);

            var second = await service.CreateAsync(user.Id, Dto("Office"));
            Assert.True(second.Success, second.Message);
            Assert.False(second.Data!.IsDefault);

            var switched = await service.SetDefaultAsync(user.Id, second.Data.Id);
            Assert.True(switched.Success, switched.Message);

            var all = await service.GetAllAsync(user.Id);
            Assert.Equal(2, all.Count);
            Assert.True(all.Single(a => a.Id == second.Data.Id).IsDefault);
            Assert.False(all.Single(a => a.Id == first.Data!.Id).IsDefault);
        }

        [Fact]
        public async Task EnsureSampleCouponsSeededAsync_SeedsOnce_WhenCatalogAlreadyExists()
        {
            using var testDb = new SqliteTestDb();
            using var db = testDb.CreateContext();
            SeedHelpers.AddCategory(db, "Audio");

            await DbSeeder.EnsureSampleCouponsSeededAsync(db, DateTime.UtcNow, NullLogger.Instance);
            var codes = await db.Coupons.Select(c => c.Code).OrderBy(c => c).ToListAsync();
            Assert.Equal(new[] { "SAVE20", "WELCOME10" }, codes);

            await DbSeeder.EnsureSampleCouponsSeededAsync(db, DateTime.UtcNow, NullLogger.Instance);
            Assert.Equal(2, await db.Coupons.CountAsync());
        }

        [Fact]
        public async Task EnsureSampleCouponsSeededAsync_AddsMissingSamples_WhenOtherCouponsExist()
        {
            using var testDb = new SqliteTestDb();
            using var db = testDb.CreateContext();
            SeedHelpers.AddCategory(db, "Audio");
            db.Coupons.Add(new Coupon
            {
                Code = "QATEST10",
                DiscountType = "percent",
                DiscountValue = 10m,
                MinOrderAmount = 50m,
                MaxUses = 5,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();

            await DbSeeder.EnsureSampleCouponsSeededAsync(db, DateTime.UtcNow, NullLogger.Instance);

            var codes = await db.Coupons.Select(c => c.Code).OrderBy(c => c).ToListAsync();
            Assert.Equal(new[] { "QATEST10", "SAVE20", "WELCOME10" }, codes);

            await DbSeeder.EnsureSampleCouponsSeededAsync(db, DateTime.UtcNow, NullLogger.Instance);
            Assert.Equal(3, await db.Coupons.CountAsync());
        }
    }
}
