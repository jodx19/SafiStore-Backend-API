using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SafiStore.Api.Models.Domain;

namespace SafiStore.Api.Data
{
    public static class DbSeeder
    {
        public static async Task SeedAsync(
            AppDbContext context,
            UserManager<ApplicationUser> userManager,
            RoleManager<IdentityRole<int>> roleManager,
            ILogger logger)
        {
            // Ensure roles exist
            foreach (var role in new[] { "Admin", "Customer", "Vendor" })
            {
                if (!await roleManager.RoleExistsAsync(role))
                    await roleManager.CreateAsync(new IdentityRole<int>(role));
            }

            // Seed the first admin ONLY when credentials are supplied through environment variables.
            // No default password is compiled in or logged.
            if (!await context.Users.AnyAsync())
            {
                var adminEmail = Environment.GetEnvironmentVariable("SEED_ADMIN_EMAIL")?.Trim();
                var adminPassword = Environment.GetEnvironmentVariable("SEED_ADMIN_PASSWORD");
                if (string.IsNullOrWhiteSpace(adminEmail)) adminEmail = "admin@safistore.com";

                if (string.IsNullOrWhiteSpace(adminPassword))
                {
                    logger.LogWarning(
                        "No admin account seeded. Set SEED_ADMIN_EMAIL and SEED_ADMIN_PASSWORD environment variables to create the initial administrator.");
                }
                else
                {
                    logger.LogInformation("Seeding initial admin account...");
                    var adminUser = new ApplicationUser
                    {
                        UserName = adminEmail,
                        Email = adminEmail,
                        FirstName = Environment.GetEnvironmentVariable("SEED_ADMIN_FIRST_NAME") ?? "Store",
                        LastName = Environment.GetEnvironmentVariable("SEED_ADMIN_LAST_NAME") ?? "Administrator",
                        Role = "Admin",
                        EmailConfirmed = true,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    };

                    var result = await userManager.CreateAsync(adminUser, adminPassword);
                    if (result.Succeeded)
                    {
                        await userManager.AddToRoleAsync(adminUser, "Admin");
                        logger.LogInformation("Initial admin account created for {Email}.", adminEmail);
                    }
                    else
                    {
                        logger.LogWarning("Failed to seed admin: {Errors}",
                            string.Join("; ", result.Errors.Select(e => e.Code)));
                    }
                }
            }

            if (await context.Categories.AnyAsync())
            {
                logger.LogInformation("Database already seeded with categories.");
                await EnsureSampleCouponsSeededAsync(context, DateTime.UtcNow, logger);
                return;
            }

            logger.LogInformation("Seeding initial data...");

            // Categories matching Frontend filter options
            var categories = new Dictionary<string, Category>
            {
                ["Computers"] = new Category { Name = "Computers" },
                ["Wearables"] = new Category { Name = "Wearables" },
                ["Phone"]     = new Category { Name = "Phone" },
                ["Audio"]     = new Category { Name = "Audio" },
                ["Gaming"]    = new Category { Name = "Gaming" },
                ["Accessories"] = new Category { Name = "Accessories" }
            };

            await context.Categories.AddRangeAsync(categories.Values);
            await context.SaveChangesAsync();

            // Reload to get IDs assigned
            foreach (var kvp in categories.ToList())
            {
                var saved = await context.Categories.FirstAsync(c => c.Name == kvp.Key);
                categories[kvp.Key] = saved;
            }

            var now = DateTime.UtcNow;
            var slugCounter = 0;

            var products = new List<Product>
            {
                // ── Laptops (Computers) ──
                new()
                {
                    Title = "MacBook Pro 16\" M3 Max",
                    Description = "Supercharged by M3 Max with up to 128GB unified memory. Stunning 16.2-inch Liquid Retina XDR display with extreme dynamic range and 1000 nits brightness. Up to 22 hours of battery life.",
                    Price = 3499.00m, Stock = 25,
                    CategoryId = categories["Computers"].Id,
                    ImageUrl = "https://images.unsplash.com/photo-1517336714731-489689fd1ca8?w=800",
                    ComparePrice = 3799.00m,
                    Rating = 4.9m,
                    CreatedAt = now, UpdatedAt = now
                },
                new()
                {
                    Title = "Dell XPS 15 OLED",
                    Description = "Intel Core i9-13900H, 32GB DDR5, 1TB SSD, NVIDIA GeForce RTX 4070. 15.6-inch 3.5K OLED InfinityEdge display with 100% DCI-P3 color gamut.",
                    Price = 2499.99m, Stock = 18,
                    CategoryId = categories["Computers"].Id,
                    ImageUrl = "https://images.unsplash.com/photo-1593642632823-8f785ba67e45?w=800",
                    Rating = 4.7m,
                    CreatedAt = now, UpdatedAt = now
                },
                new()
                {
                    Title = "ASUS ROG Zephyrus G14",
                    Description = "AMD Ryzen 9 7940HS, 16GB DDR5, RTX 4060, 14-inch QHD 165Hz display. Ultra-portable gaming powerhouse with premium build quality.",
                    Price = 1799.99m, Stock = 35,
                    CategoryId = categories["Computers"].Id,
                    ImageUrl = "https://images.unsplash.com/photo-1603302576837-37561b5f0a8a?w=800",
                    ComparePrice = 1999.99m,
                    Rating = 4.6m,
                    CreatedAt = now, UpdatedAt = now
                },
                // ── Phones (Phone) ──
                new()
                {
                    Title = "iPhone 15 Pro Max",
                    Description = "A17 Pro chip, 48MP main camera with 5x optical zoom, titanium design, 256GB storage. The ultimate iPhone with USB-C 3.0. 8K video recording at 30fps.",
                    Price = 1199.00m, Stock = 40,
                    CategoryId = categories["Phone"].Id,
                    ImageUrl = "https://images.unsplash.com/photo-1695048133142-1a735a44f0b7?w=800",
                    ComparePrice = 1399.00m,
                    Rating = 4.8m,
                    CreatedAt = now, UpdatedAt = now
                },
                new()
                {
                    Title = "Samsung Galaxy S24 Ultra",
                    Description = "Snapdragon 8 Gen 3, 200MP camera with AI editing, S Pen built-in, Galaxy AI, 512GB. AI-powered epic experience with 7 years of updates. Titanium frame.",
                    Price = 1299.99m, Stock = 30,
                    CategoryId = categories["Phone"].Id,
                    ImageUrl = "https://images.unsplash.com/photo-1705491197419-1b3e98f82d73?w=800",
                    Rating = 4.6m,
                    CreatedAt = now, UpdatedAt = now
                },
                new()
                {
                    Title = "Google Pixel 8 Pro",
                    Description = "Tensor G3, 50MP main camera with Magic Editor, 7 years of updates, 128GB. The smartest Pixel yet with advanced AI photo tools.",
                    Price = 999.00m, Stock = 45,
                    CategoryId = categories["Phone"].Id,
                    ImageUrl = "https://images.unsplash.com/photo-1696426057727-4e0d6d5d0b8c?w=800",
                    ComparePrice = 1099.00m,
                    Rating = 4.5m,
                    CreatedAt = now, UpdatedAt = now
                },
                // ── Headphones (Audio) ──
                new()
                {
                    Title = "Sony WH-1000XM5",
                    Description = "Industry-leading noise cancellation with Auto NC Optimizer. 30-hour battery life, crystal-clear hands-free calling, and exceptionally comfortable lightweight design.",
                    Price = 349.99m, Stock = 60,
                    CategoryId = categories["Audio"].Id,
                    ImageUrl = "https://images.unsplash.com/photo-1618366712010-f4ae9c647dcb?w=800",
                    ComparePrice = 399.99m,
                    Rating = 4.7m,
                    CreatedAt = now, UpdatedAt = now
                },
                new()
                {
                    Title = "Apple AirPods Pro 2",
                    Description = "Up to 2x more Active Noise Cancellation, Adaptive Transparency, personalized spatial audio. USB-C charging case with Find My support.",
                    Price = 249.00m, Stock = 80,
                    CategoryId = categories["Audio"].Id,
                    ImageUrl = "https://images.unsplash.com/photo-1606220945775-6a7831d5f4f3?w=800",
                    ComparePrice = 299.00m,
                    Rating = 4.8m,
                    CreatedAt = now, UpdatedAt = now
                },
                // ── Watches (Wearables) ──
                new()
                {
                    Title = "Apple Watch Ultra 2",
                    Description = "49mm titanium case, precision dual-frequency GPS, action button, up to 36 hours battery life. Precision dual-frequency GPS. Extreme sports companion with diving computer.",
                    Price = 799.00m, Stock = 50,
                    CategoryId = categories["Wearables"].Id,
                    ImageUrl = "https://images.unsplash.com/photo-1694566382298-205f3e1f8e14?w=800",
                    Rating = 4.8m,
                    CreatedAt = now, UpdatedAt = now
                },
                new()
                {
                    Title = "Samsung Galaxy Watch 6 Classic",
                    Description = "47mm, rotating bezel, BioActive sensor, body composition analysis, Wear OS. Classic design meets modern health tracking with sapphire crystal display.",
                    Price = 449.99m, Stock = 60,
                    CategoryId = categories["Wearables"].Id,
                    ImageUrl = "https://images.unsplash.com/photo-1694999624021-5c0c4f3f0a9e?w=800",
                    ComparePrice = 499.99m,
                    Rating = 4.5m,
                    CreatedAt = now, UpdatedAt = now
                },
                // ── Gaming ──
                new()
                {
                    Title = "PlayStation 5 Slim",
                    Description = "Ultra-fast SSD, 4K gaming, ray tracing, 825GB SSD. The best gaming experience with haptic feedback, adaptive triggers, and Tempest 3D AudioTech.",
                    Price = 499.99m, Stock = 20,
                    CategoryId = categories["Gaming"].Id,
                    ImageUrl = "https://images.unsplash.com/photo-1606813907291-d86efa9b94db?w=800",
                    Rating = 4.9m,
                    CreatedAt = now, UpdatedAt = now
                },
                // ── Accessories ──
                new()
                {
                    Title = "Logitech MX Master 3S",
                    Description = "Ergonomic wireless mouse with 8K DPI optical sensor, quiet clicks, USB-C, MagSpeed scroll wheel. 70-day battery life. Perfect for productivity.",
                    Price = 99.99m, Stock = 100,
                    CategoryId = categories["Accessories"].Id,
                    ImageUrl = "https://images.unsplash.com/photo-1629429408209-1f912961dbd8?w=800",
                    ComparePrice = 129.99m,
                    Rating = 4.6m,
                    CreatedAt = now, UpdatedAt = now
                }
            };

            // Assign deterministic SKUs/brands to seeded catalog items so search and admin views
            // have realistic data without hardcoding values on every object initializer.
            string? GuessBrand(string title)
            {
                if (title.Contains("MacBook", StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("AirPods", StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("Apple Watch", StringComparison.OrdinalIgnoreCase)) return "Apple";
                if (title.Contains("Samsung", StringComparison.OrdinalIgnoreCase)) return "Samsung";
                if (title.Contains("Sony", StringComparison.OrdinalIgnoreCase)) return "Sony";
                if (title.Contains("Dell", StringComparison.OrdinalIgnoreCase)) return "Dell";
                if (title.Contains("ASUS", StringComparison.OrdinalIgnoreCase)) return "ASUS";
                if (title.Contains("Google", StringComparison.OrdinalIgnoreCase)) return "Google";
                if (title.Contains("Logitech", StringComparison.OrdinalIgnoreCase)) return "Logitech";
                if (title.Contains("PlayStation", StringComparison.OrdinalIgnoreCase)) return "Sony";
                return null;
            }

            foreach (var product in products)
            {
                slugCounter++;
                product.Sku ??= $"SAF-{product.CategoryId:D2}-{slugCounter:D3}";
                product.Brand ??= GuessBrand(product.Title);
            }

            await context.Products.AddRangeAsync(products);
            await context.SaveChangesAsync();

            await EnsureSampleCouponsSeededAsync(context, now, logger);

            logger.LogInformation("Seeding completed: {Count} categories, {ProductCount} products.",
                categories.Count, products.Count);
        }

        /// <summary>
        /// Seeds the sample promo codes (no real-world value) that are missing from the database.
        /// Runs independently of catalog seeding so existing databases still receive them, and
        /// does not get blocked by manually created coupons.
        /// </summary>
        public static async Task EnsureSampleCouponsSeededAsync(AppDbContext context, DateTime now, ILogger logger)
        {
            var existingCodes = await context.Coupons.AsNoTracking().Select(c => c.Code).ToListAsync();
            var have = new HashSet<string>(existingCodes, StringComparer.OrdinalIgnoreCase);

            var missing = new List<Coupon>();
            if (!have.Contains("WELCOME10"))
            {
                missing.Add(new Coupon
                {
                    Code = "WELCOME10",
                    Description = "10% off orders over $100",
                    DiscountType = "percent",
                    DiscountValue = 10m,
                    MinOrderAmount = 100m,
                    MaxUses = 1000,
                    IsActive = true,
                    CreatedAt = now
                });
            }
            if (!have.Contains("SAVE20"))
            {
                missing.Add(new Coupon
                {
                    Code = "SAVE20",
                    Description = "$20 off orders over $200",
                    DiscountType = "fixed",
                    DiscountValue = 20m,
                    MinOrderAmount = 200m,
                    MaxUses = 500,
                    IsActive = true,
                    CreatedAt = now
                });
            }

            if (missing.Count == 0)
                return;

            await context.Coupons.AddRangeAsync(missing);
            await context.SaveChangesAsync();
            logger.LogInformation("Seeded {Count} sample promo code(s).", missing.Count);
        }
    }
}
