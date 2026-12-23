using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Infrastructure.Services;

namespace SafiStore.Api.Controllers
{
    [ApiController]
    [Route("api/v1/[controller]")]
    public class ProductsController : ControllerBase
    {
        private readonly IProductService _productService;

        public ProductsController(IProductService productService)
        {
            _productService = productService;
        }

        /// <summary>
        /// Paginated catalog with server-side filtering (category, search, brand, price range,
        /// availability) and sorting (featured, price-low, price-high, rating, newest, title).
        /// </summary>
        [HttpGet]
        public async Task<ActionResult<ApiResponse<PagedResult<ProductDto>>>> GetAll([FromQuery] ProductQuery query)
        {
            var result = await _productService.GetAllProductsAsync(query);
            return Ok(ApiResponse<PagedResult<ProductDto>>.Ok(result, "Products retrieved successfully"));
        }

        [HttpGet("{id:int}")]
        public async Task<ActionResult<ApiResponse<ProductDto>>> GetById(int id)
        {
            if (id <= 0)
                return BadRequest(ApiResponse<ProductDto>.Error("INVALID_ID", "Invalid product ID"));

            var product = await _productService.GetProductByIdAsync(id);
            if (product == null)
                return NotFound(ApiResponse<ProductDto>.Error("NOT_FOUND", "Product not found"));

            return Ok(ApiResponse<ProductDto>.Ok(product, "Product retrieved successfully"));
        }

        [HttpGet("categories")]
        public async Task<ActionResult<ApiResponse<CategoryDto[]>>> GetCategories()
        {
            var categories = await _productService.GetCategoriesAsync();
            return Ok(ApiResponse<CategoryDto[]>.Ok(categories.ToArray(), "Categories retrieved successfully"));
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        public async Task<ActionResult<ApiResponse<ProductDto>>> Create([FromBody] CreateProductDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponse<ProductDto>.Error("VALIDATION_ERROR", "Invalid product data", ModelState));

            var result = await _productService.CreateProductAsync(dto);
            if (!result.Success || result.Data == null)
                return MapFailure(result);

            return CreatedAtAction(nameof(GetById), new { id = result.Data.Id },
                ApiResponse<ProductDto>.Ok(result.Data, result.Message ?? "Product created successfully"));
        }

        [HttpPut("{id:int}")]
        [Authorize(Roles = "Admin")]
        public async Task<ActionResult<ApiResponse<ProductDto>>> Update(int id, [FromBody] UpdateProductDto dto)
        {
            if (id <= 0)
                return BadRequest(ApiResponse<ProductDto>.Error("INVALID_ID", "Invalid product ID"));

            if (!ModelState.IsValid)
                return BadRequest(ApiResponse<ProductDto>.Error("VALIDATION_ERROR", "Invalid product data", ModelState));

            var result = await _productService.UpdateProductAsync(id, dto);
            if (!result.Success || result.Data == null)
                return MapFailure(result);

            return Ok(ApiResponse<ProductDto>.Ok(result.Data, result.Message ?? "Product updated successfully"));
        }

        [HttpDelete("{id:int}")]
        [Authorize(Roles = "Admin")]
        public async Task<ActionResult<ApiResponse<bool>>> Delete(int id)
        {
            if (id <= 0)
                return BadRequest(ApiResponse<bool>.Error("INVALID_ID", "Invalid product ID"));

            var result = await _productService.DeleteProductAsync(id);
            if (!result.Success)
                return MapFailure(result);

            return Ok(ApiResponse<bool>.Ok(true, result.Message ?? "Product deleted successfully"));
        }

        private ActionResult<ApiResponse<T>> MapFailure<T>(ServiceResult<T> result)
        {
            var code = result.ErrorCode ?? "PRODUCT_ERROR";
            var message = result.Message ?? "Product operation failed";
            return code switch
            {
                "NOT_FOUND" => NotFound(ApiResponse<T>.Error(code, message)),
                "PRODUCT_TITLE_EXISTS" or "SKU_EXISTS" or "INVALID_VARIANT" or "CONCURRENCY_CONFLICT" =>
                    Conflict(ApiResponse<T>.Error(code, message)),
                _ => BadRequest(ApiResponse<T>.Error(code, message))
            };
        }
    }
}
