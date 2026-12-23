namespace SafiStore.Api.Models.Domain
{
    /// <summary>
    /// A purchasable configuration of a product (e.g. "256 GB / Black").
    /// Variants carry their own SKU and optional price override.
    /// </summary>
    public class ProductVariant
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Sku { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public int Stock { get; set; }
        public bool IsActive { get; set; } = true;
        public Product Product { get; set; } = null!;
    }
}
