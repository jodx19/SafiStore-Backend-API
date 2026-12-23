namespace SafiStore.Api.Application.DTOs
{
    /// <summary>Clean catalog projection returned by list and detail endpoints.</summary>
    public class ProductDto
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string? Sku { get; set; }
        public string? Brand { get; set; }
        public decimal Price { get; set; }
        public int Stock { get; set; }
        public int CategoryId { get; set; }
        public string CategoryName { get; set; } = string.Empty;
        public string? ImageUrl { get; set; }
        public List<string> Images { get; set; } = new();
        public decimal Rating { get; set; }
        public int ReviewCount { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public decimal? ComparePrice { get; set; }
        public bool IsNew { get; set; }
        public bool IsSale { get; set; }
        public bool InStock { get; set; }
        public List<ProductVariantDto> Variants { get; set; } = new();
    }

    public class ProductVariantDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Sku { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public int Stock { get; set; }
    }

    public class ProductVariantInputDto
    {
        public string Name { get; set; } = string.Empty;
        public string? Sku { get; set; }
        public decimal Price { get; set; }
        public int Stock { get; set; }
    }

    /// <summary>Query parameters accepted by GET /api/v1/products.</summary>
    public class ProductQuery
    {
        private const int MaxPageSize = 100;
        private int _page = 1;
        private int _pageSize = 12;

        public int Page { get => _page; set => _page = value < 1 ? 1 : value; }
        public int PageSize { get => _pageSize; set => _pageSize = value < 1 ? 12 : Math.Min(value, MaxPageSize); }
        public string? Category { get; set; }
        public string? Search { get; set; }
        public decimal? MinPrice { get; set; }
        public decimal? MaxPrice { get; set; }
        public bool? InStock { get; set; }
        public string? Sort { get; set; }
        public string? Brand { get; set; }
    }

    public class PaginationDto
    {
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int Total { get; set; }
        public int TotalPages { get; set; }
    }

    public class PagedResult<T>
    {
        public List<T> Products { get; set; } = new();
        public PaginationDto Pagination { get; set; } = new();
    }
}
