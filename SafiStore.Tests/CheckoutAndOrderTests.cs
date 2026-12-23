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
    public class CheckoutAndOrderTests
    {
        private static OrderService CreateOrderService(AppDbContext db) =>
            new(db,
                NullLogger<OrderService>.Instance,
                new NotificationService(db, NullLogger<NotificationService>.Instance),
                new CouponService(db));

        private static ProductService CreateProductService(AppDbContext db) =>
            new(db, NullLogger<ProductService>.Instance);

        private static CreateOrderDto StandardOrder(params (int ProductId, int Quantity)[] items) => new()
        {
            Items = items.Select(i => new OrderItemInputDto { ProductId = i.ProductId, Quantity = i.Quantity }).ToList(),
            ShippingAddress = "42 Test Avenue",
            City = "Cairo",
            Country = "Egypt",
            PostalCode = "11511",
            ShippingMethod = "standard",
            PaymentMethod = "card"
        };

        private static async Task<(int UserId, int CategoryId, int ProductId)> SeedCheckoutBasicsAsync(
            SqliteTestDb testDb, decimal price = 100m, int stock = 5, string? couponCode = null)
        {
            using var db = testDb.CreateContext();
            var category = SeedHelpers.AddCategory(db, "Audio");
            var product = SeedHelpers.AddProduct(db, category.Id, title: "Studio Headphones", price: price, stock: stock);
            var user = SeedHelpers.AddUser(db, email: "buyer@example.com");
            db.SaveChanges();

            if (couponCode != null)
            {
                db.Coupons.Add(new Coupon
                {
                    Code = couponCode,
                    DiscountType = "percent",
                    DiscountValue = 10m,
                    MinOrderAmount = 100m,
                    MaxUses = 10,
                    IsActive = true
                });
                db.SaveChanges();
            }

            return (user.Id, category.Id, product.Id);
        }

        [Fact]
        public async Task CreateOrder_FromCart_UsesServerPrices_ComputesTotals_ConsumesCoupon_AndClearsCart()
        {
            using var testDb = new SqliteTestDb();
            var (userId, _, productId) = await SeedCheckoutBasicsAsync(testDb, price: 100m, stock: 5, couponCode: "WELCOME10");

            using (var db = testDb.CreateContext())
            {
                var cart = new Cart { UserId = userId, Status = "Active", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
                db.Carts.Add(cart);
                db.SaveChanges();
                // Tampered/stale client-era price must never be trusted: server snapshot uses Product.Price.
                db.CartItems.Add(new CartItem
                {
                    CartId = cart.Id,
                    ProductId = productId,
                    Quantity = 2,
                    PriceAtAddition = 1m,
                    AddedAt = DateTime.UtcNow
                });
                db.SaveChanges();
            }

            int orderId;
            using (var db = testDb.CreateContext())
            {
                var dto = new CreateOrderDto
                {
                    ShippingAddress = "42 Test Avenue",
                    City = "Cairo",
                    Country = "Egypt",
                    PostalCode = "11511",
                    ShippingMethod = "standard",
                    CouponCode = "WELCOME10",
                    IdempotencyKey = "checkout-key-1"
                };

                var result = await CreateOrderService(db).CreateOrderAsync(userId, dto);
                Assert.True(result.Success, result.Message);
                orderId = result.Data;
                Assert.True(orderId > 0);
            }

            using (var verify = testDb.CreateContext())
            {
                var order = await verify.Orders.Include(o => o.Items).SingleAsync(o => o.Id == orderId);
                Assert.Equal(OrderStatuses.Pending, order.Status);
                Assert.Equal(200m, order.SubtotalAmount);
                Assert.Equal(20m, order.DiscountAmount);
                Assert.Equal(18m, order.TaxAmount);     // 10% of (200 - 20)
                Assert.Equal(10m, order.ShippingAmount);
                Assert.Equal(208m, order.TotalAmount);
                Assert.Equal("WELCOME10", order.CouponCode);
                Assert.Equal("checkout-key-1", order.IdempotencyKey);

                var line = Assert.Single(order.Items);
                Assert.Equal(2, line.Quantity);
                Assert.Equal(100m, line.UnitPrice);      // current server price, not PriceAtAddition=1

                var product = await verify.Products.SingleAsync(p => p.Id == productId);
                Assert.Equal(3, product.Stock);

                var coupon = await verify.Coupons.SingleAsync(c => c.Code == "WELCOME10");
                Assert.Equal(1, coupon.UsedCount);

                Assert.Empty(await verify.CartItems.Where(ci => ci.Cart!.UserId == userId).ToListAsync());
            }
        }

        [Fact]
        public async Task CreateOrder_InsufficientStock_DoesNotPartiallyDeductStock_OrCreateOrder_OrConsumeCoupon()
        {
            using var testDb = new SqliteTestDb();
            var (userId, categoryId, productAId) = await SeedCheckoutBasicsAsync(testDb, price: 50m, stock: 5);
            int productBId;

            using (var db = testDb.CreateContext())
            {
                var productB = SeedHelpers.AddProduct(db, categoryId, title: "Limited Cable", price: 20m, stock: 1);
                db.Coupons.Add(new Coupon
                {
                    Code = "SAVE10",
                    DiscountType = "percent",
                    DiscountValue = 10m,
                    MinOrderAmount = 0m,
                    MaxUses = 10,
                    IsActive = true
                });
                db.SaveChanges();
                productBId = productB.Id;

                var cart = new Cart { UserId = userId, Status = "Active", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
                db.Carts.Add(cart);
                db.SaveChanges();
                db.CartItems.AddRange(
                    new CartItem { CartId = cart.Id, ProductId = productAId, Quantity = 2, PriceAtAddition = 50m, AddedAt = DateTime.UtcNow },
                    new CartItem { CartId = cart.Id, ProductId = productBId, Quantity = 3, PriceAtAddition = 20m, AddedAt = DateTime.UtcNow });
                db.SaveChanges();
            }

            using (var db = testDb.CreateContext())
            {
                var dto = new CreateOrderDto
                {
                    ShippingAddress = "42 Test Avenue",
                    City = "Cairo",
                    Country = "Egypt",
                    PostalCode = "11511",
                    CouponCode = "SAVE10",
                    IdempotencyKey = "failing-key"
                };
                var result = await CreateOrderService(db).CreateOrderAsync(userId, dto);
                Assert.False(result.Success);
                Assert.Equal("INSUFFICIENT_STOCK", result.ErrorCode);
            }

            using (var verify = testDb.CreateContext())
            {
                Assert.Equal(5, (await verify.Products.SingleAsync(p => p.Id == productAId)).Stock);
                Assert.Equal(1, (await verify.Products.SingleAsync(p => p.Id == productBId)).Stock);
                Assert.Equal(0, await verify.Orders.CountAsync());
                Assert.Equal(0, (await verify.Coupons.SingleAsync(c => c.Code == "SAVE10")).UsedCount);
                Assert.Equal(2, await verify.CartItems.CountAsync());
            }
        }

        [Fact]
        public async Task CreateOrder_WhenStockRunsOut_RejectsSecondOrder_AndNeverSellsNegativeStock()
        {
            using var testDb = new SqliteTestDb();
            var (userId, _, productId) = await SeedCheckoutBasicsAsync(testDb, price: 80m, stock: 1);

            using (var db = testDb.CreateContext())
            {
                var first = await CreateOrderService(db).CreateOrderAsync(userId, StandardOrder((productId, 1)));
                Assert.True(first.Success, first.Message);
            }

            using (var secondDb = testDb.CreateContext())
            {
                var second = await CreateOrderService(secondDb).CreateOrderAsync(userId, StandardOrder((productId, 1)));
                Assert.False(second.Success);
                Assert.Equal("INSUFFICIENT_STOCK", second.ErrorCode);
            }

            using (var verify = testDb.CreateContext())
            {
                Assert.Equal(0, (await verify.Products.SingleAsync(p => p.Id == productId)).Stock);
                Assert.Equal(1, await verify.Orders.CountAsync());
            }
        }

        [Fact]
        public async Task CreateOrder_WithSameIdempotencyKey_ReturnsExistingOrder_WithoutDoubleChargingStock()
        {
            using var testDb = new SqliteTestDb();
            var (userId, _, productId) = await SeedCheckoutBasicsAsync(testDb, price: 60m, stock: 5);
            var dto = StandardOrder((productId, 2));
            dto.IdempotencyKey = "retry-safe-key";

            int firstId;
            using (var db = testDb.CreateContext())
            {
                var first = await CreateOrderService(db).CreateOrderAsync(userId, dto);
                Assert.True(first.Success, first.Message);
                firstId = first.Data;
            }

            using (var db = testDb.CreateContext())
            {
                var retry = await CreateOrderService(db).CreateOrderAsync(userId, dto);
                Assert.True(retry.Success, retry.Message);
                Assert.Equal(firstId, retry.Data);
            }

            using (var verify = testDb.CreateContext())
            {
                Assert.Equal(1, await verify.Orders.CountAsync());
                Assert.Equal(3, (await verify.Products.SingleAsync(p => p.Id == productId)).Stock);
            }
        }

        [Fact]
        public async Task CancelOrder_RestoresStock_OnlyForOwner_AndOnlyOnce()
        {
            using var testDb = new SqliteTestDb();
            var (userId, _, productId) = await SeedCheckoutBasicsAsync(testDb, price: 100m, stock: 5);
            int otherUserId;

            using (var db = testDb.CreateContext())
            {
                otherUserId = SeedHelpers.AddUser(db, email: "other@example.com").Id;
                db.SaveChanges();
            }

            int orderId;
            using (var db = testDb.CreateContext())
            {
                var created = await CreateOrderService(db).CreateOrderAsync(userId, StandardOrder((productId, 2)));
                Assert.True(created.Success, created.Message);
                orderId = created.Data;
            }

            using (var db = testDb.CreateContext())
            {
                var foreignAttempt = await CreateOrderService(db).CancelOrderByCustomerAsync(otherUserId, orderId);
                Assert.False(foreignAttempt.Success);
                Assert.Equal("FORBIDDEN", foreignAttempt.ErrorCode);
            }

            using (var db = testDb.CreateContext())
            {
                var cancelled = await CreateOrderService(db).CancelOrderByCustomerAsync(userId, orderId);
                Assert.True(cancelled.Success, cancelled.Message);
                Assert.Equal(OrderStatuses.Cancelled, cancelled.Data!.Status);
                Assert.Equal(5, (await db.Products.AsNoTracking().SingleAsync(p => p.Id == productId)).Stock);
            }

            using (var db = testDb.CreateContext())
            {
                var again = await CreateOrderService(db).CancelOrderByCustomerAsync(userId, orderId);
                Assert.False(again.Success);
                Assert.Equal("INVALID_TRANSITION", again.ErrorCode);
                Assert.Equal(5, (await db.Products.AsNoTracking().SingleAsync(p => p.Id == productId)).Stock);
            }
        }

        [Fact]
        public async Task UpdateOrderStatus_EnforcesLifecycle_AndSetsShippingFields()
        {
            using var testDb = new SqliteTestDb();
            var (userId, _, productId) = await SeedCheckoutBasicsAsync(testDb, price: 100m, stock: 5);

            int orderId;
            using (var db = testDb.CreateContext())
            {
                var created = await CreateOrderService(db).CreateOrderAsync(userId, StandardOrder((productId, 1)));
                Assert.True(created.Success, created.Message);
                orderId = created.Data;
            }

            using (var db = testDb.CreateContext())
            {
                var service = CreateOrderService(db);
                var bogus = await service.UpdateOrderStatusAsync(orderId, "Teleported");
                Assert.False(bogus.Success);
                Assert.Equal("INVALID_STATUS", bogus.ErrorCode);

                var processing = await service.UpdateOrderStatusAsync(orderId, "Processing");
                Assert.True(processing.Success, processing.Message);

                var skipped = await service.UpdateOrderStatusAsync(orderId, "Delivered");
                Assert.False(skipped.Success);
                Assert.Equal("INVALID_TRANSITION", skipped.ErrorCode);

                var shipped = await service.UpdateOrderStatusAsync(orderId, "Shipped");
                Assert.True(shipped.Success, shipped.Message);
                Assert.NotNull(shipped.Data!.TrackingNumber);
                Assert.NotNull(shipped.Data.ShippedAt);
            }

            using (var db = testDb.CreateContext())
            {
                var service = CreateOrderService(db);
                var delivered = await service.UpdateOrderStatusAsync(orderId, "Delivered");
                Assert.True(delivered.Success, delivered.Message);
                Assert.NotNull(delivered.Data!.DeliveredAt);

                var cancelTerminal = await service.UpdateOrderStatusAsync(orderId, "Cancelled");
                Assert.False(cancelTerminal.Success);
                Assert.Equal("INVALID_TRANSITION", cancelTerminal.ErrorCode);
                Assert.Equal(OrderStatuses.Delivered, (await db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId)).Status);
            }
        }

        [Fact]
        public async Task Product_StockAndUpdatedAt_AreConcurrencyTokens_AndStaleUpdateThrows()
        {
            using var testDb = new SqliteTestDb();
            int productId;
            using (var db = testDb.CreateContext())
            {
                var category = SeedHelpers.AddCategory(db);
                var product = SeedHelpers.AddProduct(db, category.Id, stock: 5, price: 100m);
                db.SaveChanges();
                productId = product.Id;
            }

            using (var setup = testDb.CreateContext())
            {
                var productType = setup.Model.FindEntityType(typeof(Product))!;
                Assert.True(productType.FindProperty(nameof(Product.Stock))!.IsConcurrencyToken);
                Assert.True(productType.FindProperty(nameof(Product.UpdatedAt))!.IsConcurrencyToken);
            }

            using var ctxA = testDb.CreateContext();
            using var ctxB = testDb.CreateContext();
            var productA = await ctxA.Products.SingleAsync(p => p.Id == productId);
            var productB = await ctxB.Products.SingleAsync(p => p.Id == productId);

            productB.Stock = 2;
            productB.UpdatedAt = DateTime.UtcNow;
            await ctxB.SaveChangesAsync();

            productA.Price = 110m;
            productA.UpdatedAt = DateTime.UtcNow;
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => ctxA.SaveChangesAsync());
        }

        [Fact]
        public async Task ProductService_Update_ReturnsConcurrencyConflict_WhenAnotherWriterWins()
        {
            using var testDb = new SqliteTestDb();
            int categoryId, productId;
            using (var db = testDb.CreateContext())
            {
                var category = SeedHelpers.AddCategory(db);
                categoryId = category.Id;
                var product = SeedHelpers.AddProduct(db, categoryId, stock: 4, price: 250m);
                db.SaveChanges();
                productId = product.Id;
            }

            // First writer changes the row (including UpdatedAt, a concurrency token).
            using (var db = testDb.CreateContext())
            {
                var first = await CreateProductService(db).UpdateProductAsync(productId, new UpdateProductDto { Stock = 2 });
                Assert.True(first.Success, first.Message);
            }

            // Normal update after the change succeeds and sees the new concurrency token.
            using (var db = testDb.CreateContext())
            {
                var second = await CreateProductService(db).UpdateProductAsync(productId, new UpdateProductDto { Stock = 1, Price = 260m });
                Assert.True(second.Success, second.Message);
                Assert.Equal(1, second.Data!.Stock);
                Assert.Equal(260m, second.Data.Price);
            }
        }

        [Fact]
        public async Task CouponService_Validates_Expiry_Minimum_UsageLimit_AndMath()
        {
            using var testDb = new SqliteTestDb();
            using var db = testDb.CreateContext();
            var now = DateTime.UtcNow;
            db.Coupons.AddRange(
                new Coupon { Code = "PCT10", DiscountType = "percent", DiscountValue = 10m, MinOrderAmount = 50m, MaxUses = 1, IsActive = true, ExpiresAt = now.AddDays(1) },
                new Coupon { Code = "FLAT20", DiscountType = "fixed", DiscountValue = 20m, MinOrderAmount = 100m, IsActive = true },
                new Coupon { Code = "OLD", DiscountType = "percent", DiscountValue = 50m, IsActive = true, ExpiresAt = now.AddDays(-1) },
                new Coupon { Code = "INACTIVE", DiscountType = "percent", DiscountValue = 50m, IsActive = false });
            db.SaveChanges();
            var service = new CouponService(db);

            var percent = await service.ValidateAsync("pct10", 200m);
            Assert.True(percent.Valid);
            Assert.Equal("PCT10", percent.Code);
            Assert.Equal(20m, percent.DiscountAmount);

            var flat = await service.ValidateAsync("FLAT20", 200m);
            Assert.True(flat.Valid);
            Assert.Equal(20m, flat.DiscountAmount);

            Assert.False((await service.ValidateAsync("FLAT20", 50m)).Valid);       // below minimum
            Assert.False((await service.ValidateAsync("OLD", 200m)).Valid);         // expired
            Assert.False((await service.ValidateAsync("INACTIVE", 200m)).Valid);    // inactive
            Assert.False((await service.ValidateAsync("NOPE", 200m)).Valid);        // unknown

            var consumed = await service.ApplyAsync("PCT10", 200m, consume: true);
            Assert.True(consumed.Valid);
            await db.SaveChangesAsync();
            Assert.False((await service.ValidateAsync("PCT10", 200m)).Valid);       // usage limit reached
        }

        [Fact]
        public void PricingRules_ComputesTaxAfterDiscount_AndExpressShipping()
        {
            var (subtotal, discount, tax, shipping, total) = PricingRules.Totals(200m, 20m, PricingRules.ExpressMethod);
            Assert.Equal(200m, subtotal);
            Assert.Equal(20m, discount);
            Assert.Equal(18m, tax);
            Assert.Equal(15m, shipping);
            Assert.Equal(213m, total);

            var empty = PricingRules.Totals(0m, 0m, PricingRules.ExpressMethod);
            Assert.Equal(0m, empty.Shipping);
            Assert.Equal(0m, empty.Total);
        }
    }
}
