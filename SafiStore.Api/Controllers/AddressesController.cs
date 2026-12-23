using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Common.Extensions;
using SafiStore.Api.Infrastructure.Services;

namespace SafiStore.Api.Controllers
{
    [ApiController]
    [Route("api/v1/addresses")]
    [Authorize]
    public class AddressesController : ControllerBase
    {
        private readonly IAddressService _addressService;
        public AddressesController(IAddressService addressService) => _addressService = addressService;

        [HttpGet]
        public async Task<ActionResult<ApiResponse<List<AddressDto>>>> GetAll()
        {
            var list = await _addressService.GetAllAsync(User.GetUserIdOrThrow());
            return Ok(ApiResponse<List<AddressDto>>.Ok(list, "Addresses retrieved"));
        }

        [HttpPost]
        public async Task<ActionResult<ApiResponse<AddressDto>>> Create([FromBody] SaveAddressDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponse<AddressDto>.Error("VALIDATION_ERROR", "Invalid address data", ModelState));

            var result = await _addressService.CreateAsync(User.GetUserIdOrThrow(), dto);
            if (!result.Success || result.Data == null)
                return BadRequest(ApiResponse<AddressDto>.Error(result.ErrorCode ?? "ADDRESS_ERROR", result.Message ?? "Unable to save address"));

            return Ok(ApiResponse<AddressDto>.Ok(result.Data, result.Message ?? "Address saved"));
        }

        [HttpPut("{id:int}")]
        public async Task<ActionResult<ApiResponse<AddressDto>>> Update(int id, [FromBody] SaveAddressDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponse<AddressDto>.Error("VALIDATION_ERROR", "Invalid address data", ModelState));

            var result = await _addressService.UpdateAsync(User.GetUserIdOrThrow(), id, dto);
            if (!result.Success || result.Data == null)
            {
                return result.ErrorCode == "NOT_FOUND"
                    ? NotFound(ApiResponse<AddressDto>.Error("NOT_FOUND", result.Message ?? "Address not found"))
                    : BadRequest(ApiResponse<AddressDto>.Error(result.ErrorCode ?? "ADDRESS_ERROR", result.Message ?? "Unable to update address"));
            }
            return Ok(ApiResponse<AddressDto>.Ok(result.Data, result.Message ?? "Address updated"));
        }

        [HttpDelete("{id:int}")]
        public async Task<ActionResult<ApiResponse<bool>>> Delete(int id)
        {
            var result = await _addressService.DeleteAsync(User.GetUserIdOrThrow(), id);
            if (!result.Success)
                return NotFound(ApiResponse<bool>.Error("NOT_FOUND", result.Message ?? "Address not found"));
            return Ok(ApiResponse<bool>.Ok(true, result.Message ?? "Address deleted"));
        }

        [HttpPost("{id:int}/default")]
        public async Task<ActionResult<ApiResponse<bool>>> SetDefault(int id)
        {
            var result = await _addressService.SetDefaultAsync(User.GetUserIdOrThrow(), id);
            if (!result.Success)
                return NotFound(ApiResponse<bool>.Error("NOT_FOUND", result.Message ?? "Address not found"));
            return Ok(ApiResponse<bool>.Ok(true, result.Message ?? "Default address updated"));
        }
    }
}
