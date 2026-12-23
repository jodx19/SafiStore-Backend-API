using Microsoft.EntityFrameworkCore;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Common.Extensions;
using SafiStore.Api.Data;
using SafiStore.Api.Models.Domain;

namespace SafiStore.Api.Infrastructure.Services
{
    /// <summary>
    /// Shopping cart business logic. Every operation is scoped by userId so a customer
    /// can never read or mutate another customer's cart.
    /// </summary>
    public class CartService : ICartService
    {
        private const int MaxQuantityPerLine = 999;
        private readonly AppDbContext _context;

        public CartService(AppDbContext context) => _context = context;

        private static CartItemDto MapItem(CartItem item) => new()
        {
            Id = item.Id,
            ProductId = item.ProductId,
            ProductTitle = item.Product?.Title ?? string.Empty,
            ProductImage = item.Product?.ImageUrl ?? string.Empty,
            Sku = item.Product?.Sku,
            Quantity = item.Quantity,
            Stock = item.Product?.Stock ?? 0,
            IsAvailable = item.Product != null && !item.Product.IsDeleted && item.Product.Stock >= item.Quantity,
            PriceAtAddition = item.PriceAtAddition,
            TotalPrice = PricingRules.RoundMoney(item.Quantity * item.PriceAtAddition),
            AddedAt = new DateTimeOffset(DateTime.SpecifyKind(item.AddedAt, DateTimeKind.Utc))
        };

        public async Task<CartDto> GetCartAsync(int userId, CancellationToken ct = default)
        {
            var cart = await _context.Carts
                .AsNoTracking()
                .Include(c => c.Items)
                    .ThenInclude(ci => ci.Product)
                .FirstOrDefaultAsync(c => c.UserId == userId, ct);

            var items = cart?.Items
                .OrderBy(i => i.Id)
                .Select(MapItem)
                .ToList() ?? new List<CartItemDto>();

            var subtotal = items.Sum(i => i.TotalPrice);
            var (subtotalR, _, tax, shipping, total) = PricingRules.Totals(subtotal, 0m, PricingRules.StandardMethod);

            return new CartDto
            {
                Items = items,
                Subtotal = subtotalR,
                Tax = tax,
                Shipping = shipping,
                Total = total
            };
        }

        public async Task<ServiceResult<CartItemDto>> AddToCartAsync(int userId, int productId, int quantity, CancellationToken ct = default)
        {
            if (quantity < 1 || quantity > MaxQuantityPerLine)
                return ServiceResult<CartItemDto>.Fail("INVALID_QUANTITY", $"Quantity must be between 1 and {MaxQuantityPerLine}.");

            if (!await _context.Users.AnyAsync(u => u.Id == userId, ct))
                return ServiceResult<CartItemDto>.Fail("USER_NOT_FOUND", "User not found");

            var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == productId && !p.IsDeleted, ct);
            if (product == null)
                return ServiceResult<CartItemDto>.Fail("PRODUCT_NOT_FOUND", "Product not found");
            if (product.Stock < quantity)
                return ServiceResult<CartItemDto>.Fail("INSUFFICIENT_STOCK", $"Insufficient stock. Only {product.Stock} left.");

            var cart = await _context.Carts
                .Include(c => c.Items)
                .FirstOrDefaultAsync(c => c.UserId == userId, ct);

            if (cart == null)
            {
                cart = new Cart
                {
                    UserId = userId,
                    Status = "Active",
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                _context.Carts.Add(cart);
                try
                {
                    await _context.SaveChangesAsync(ct);
                }
                catch (DbUpdateException dbEx) when (dbEx.IsUniqueConstraintViolation())
                {
                    _context.Entry(cart).State = EntityState.Detached;
                    cart = await _context.Carts.Include(c => c.Items).FirstOrDefaultAsync(c => c.UserId == userId, ct);
                    if (cart == null)
                        return ServiceResult<CartItemDto>.Fail("CART_CREATE_FAILED", "Unable to create cart");
                }
            }

            var existing = cart.Items.FirstOrDefault(ci => ci.ProductId == productId);
            var newQuantity = (existing?.Quantity ?? 0) + quantity;
            if (newQuantity > product.Stock)
                return ServiceResult<CartItemDto>.Fail("INSUFFICIENT_STOCK",
                    $"Insufficient stock. You already have {existing?.Quantity ?? 0} in your cart and only {product.Stock} are available.");
            if (newQuantity > MaxQuantityPerLine)
                return ServiceResult<CartItemDto>.Fail("INVALID_QUANTITY", $"Quantity must be between 1 and {MaxQuantityPerLine}.");

            CartItem cartItem;
            if (existing != null)
            {
                existing.Quantity = newQuantity;
                cartItem = existing;
            }
            else
            {
                cartItem = new CartItem
                {
                    CartId = cart.Id,
                    ProductId = productId,
                    Quantity = quantity,
                    PriceAtAddition = product.Price,
                    AddedAt = DateTime.UtcNow
                };
                _context.CartItems.Add(cartItem);
                cart.Items.Add(cartItem);
            }

            cart.UpdatedAt = DateTime.UtcNow;

            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException dbEx) when (dbEx.IsUniqueConstraintViolation())
            {
                _context.ChangeTracker.Clear();
                var existingNow = await _context.CartItems
                    .Include(ci => ci.Product)
                    .FirstOrDefaultAsync(ci => ci.Cart!.UserId == userId && ci.ProductId == productId, ct);
                if (existingNow == null)
                    return ServiceResult<CartItemDto>.Fail("CART_UPDATE_FAILED", "Unable to update cart item");
                existingNow.Quantity = Math.Min(existingNow.Quantity + quantity, product.Stock);
                await _context.SaveChangesAsync(ct);
                return ServiceResult<CartItemDto>.SuccessResult(MapItem(existingNow), "Item added to cart");
            }

            cartItem.Product = product;
            return ServiceResult<CartItemDto>.SuccessResult(MapItem(cartItem), "Item added to cart");
        }

        public async Task<ServiceResult<CartItemDto>> UpdateCartItemAsync(int userId, int cartItemId, int quantity, CancellationToken ct = default)
        {
            if (quantity < 1 || quantity > MaxQuantityPerLine)
                return ServiceResult<CartItemDto>.Fail("INVALID_QUANTITY", $"Quantity must be between 1 and {MaxQuantityPerLine}.");

            var cart = await _context.Carts
                .Include(c => c.Items)
                    .ThenInclude(ci => ci.Product)
                .FirstOrDefaultAsync(c => c.UserId == userId, ct);

            if (cart == null)
                return ServiceResult<CartItemDto>.Fail("NOT_FOUND", "Cart not found");

            var item = cart.Items.FirstOrDefault(ci => ci.Id == cartItemId);
            if (item == null)
                return ServiceResult<CartItemDto>.Fail("NOT_FOUND", "Cart item not found");

            if (item.Product == null || item.Product.IsDeleted)
                return ServiceResult<CartItemDto>.Fail("PRODUCT_UNAVAILABLE", "This product is no longer available.");
            if (item.Product.Stock < quantity)
                return ServiceResult<CartItemDto>.Fail("INSUFFICIENT_STOCK", $"Insufficient stock. Only {item.Product.Stock} left.");

            item.Quantity = quantity;
            cart.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);

            return ServiceResult<CartItemDto>.SuccessResult(MapItem(item), "Cart item updated");
        }

        public async Task<ServiceResult<bool>> RemoveFromCartAsync(int userId, int cartItemId, CancellationToken ct = default)
        {
            var cart = await _context.Carts
                .Include(c => c.Items)
                .FirstOrDefaultAsync(c => c.UserId == userId, ct);

            if (cart == null)
                return ServiceResult<bool>.Fail("NOT_FOUND", "Cart not found");

            var item = cart.Items.FirstOrDefault(ci => ci.Id == cartItemId);
            if (item == null)
                return ServiceResult<bool>.Fail("NOT_FOUND", "Cart item not found");

            _context.CartItems.Remove(item);
            cart.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return ServiceResult<bool>.SuccessResult(true, "Item removed");
        }

        public async Task<ServiceResult<bool>> ClearCartAsync(int userId, CancellationToken ct = default)
        {
            var cart = await _context.Carts
                .Include(c => c.Items)
                .FirstOrDefaultAsync(c => c.UserId == userId, ct);

            if (cart == null)
                return ServiceResult<bool>.SuccessResult(true, "Cart cleared");

            _context.CartItems.RemoveRange(cart.Items);
            cart.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return ServiceResult<bool>.SuccessResult(true, "Cart cleared");
        }
    }
}
