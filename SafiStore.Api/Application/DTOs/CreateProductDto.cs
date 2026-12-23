using System.ComponentModel.DataAnnotations;

namespace SafiStore.Api.Application.DTOs
{
    public class CreateProductDto
    {
        [Required]
        [StringLength(200, MinimumLength = 3)]
        public required string Title { get; set; }

        [Required]
        [StringLength(2000, MinimumLength = 10)]
        public required string Description { get; set; }

        [Required]
        [Range(0.01, 999999.99)]
        public decimal Price { get; set; }

        [Required]
        [Range(0, int.MaxValue)]
        public int Stock { get; set; }

        [Required]
        public int CategoryId { get; set; }

        [StringLength(64)]
        public string? Sku { get; set; }

        [StringLength(100)]
        public string? Brand { get; set; }

        [Url]
        [StringLength(1000)]
        public string? ImageUrl { get; set; }

        [Range(0, 999999.99)]
        public decimal? ComparePrice { get; set; }

        [MaxLength(50)]
        public List<ProductVariantInputDto>? Variants { get; set; }
    }
}
