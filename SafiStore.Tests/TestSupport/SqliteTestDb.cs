using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SafiStore.Api.Data;
using SafiStore.Api.Models.Domain;

namespace SafiStore.Tests.TestSupport
{
    /// <summary>
    /// Real relational (SQLite in-memory) database shared through a single open connection.
    /// Supports transactions, ExecuteUpdate and concurrency tokens — unlike the EF InMemory provider.
    /// </summary>
    public sealed class SqliteTestDb : IDisposable
    {
        private readonly SqliteConnection _connection;
        public DbContextOptions<AppDbContext> Options { get; }

        public SqliteTestDb()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();
            Options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(_connection)
                .EnableSensitiveDataLogging()
                .Options;

            using var db = CreateContext();
            db.Database.EnsureCreated();
        }

        public AppDbContext CreateContext() => new(Options);

        public void Dispose()
        {
            _connection.Dispose();
        }
    }

    public static class SeedHelpers
    {
        public static Category AddCategory(AppDbContext db, string name = "Audio")
        {
            var category = new Category { Name = name };
            db.Categories.Add(category);
            db.SaveChanges(); // assign the identity so dependent products can reference it
            return category;
        }

        public static Product AddProduct(
            AppDbContext db,
            int categoryId,
            string title = "Test Headphones",
            decimal price = 100m,
            int stock = 5,
            string? sku = null,
            string? brand = "TestBrand",
            string description = "Reliable test product description.",
            decimal? rating = 4.5m,
            decimal? comparePrice = null)
        {
            var now = DateTime.UtcNow;
            var product = new Product
            {
                Title = title,
                Description = description,
                Price = price,
                Stock = stock,
                CategoryId = categoryId,
                Sku = sku ?? $"SKU-{Guid.NewGuid():N}"[..16],
                Brand = brand,
                ImageUrl = "https://example.com/image.jpg",
                Rating = rating,
                ComparePrice = comparePrice,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Products.Add(product);
            return product;
        }

        public static ApplicationUser AddUser(AppDbContext db, int? id = null, string email = "user@example.com", string role = "Customer")
        {
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                NormalizedEmail = email.ToUpperInvariant(),
                NormalizedUserName = email.ToUpperInvariant(),
                FirstName = "Test",
                LastName = "User",
                Role = role,
                IsActive = true,
                EmailConfirmed = true,
                CreatedAt = DateTime.UtcNow,
                Address = "123 Private Street, Secret City",
                PhoneNumber = "+1-555-0100"
            };
            if (id.HasValue)
            {
                user.Id = id.Value;
                db.Users.Add(user);
            }
            else
            {
                db.Users.Add(user);
            }
            db.SaveChanges(); // assign identity so callers can read user.Id immediately
            return user;
        }
    }
}
