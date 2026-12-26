using Microsoft.EntityFrameworkCore;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Data;
using SafiStore.Api.Models.Domain;

namespace SafiStore.Api.Infrastructure.Services
{
    public interface IAddressService
    {
        Task<List<AddressDto>> GetAllAsync(int userId, CancellationToken ct = default);
        Task<ServiceResult<AddressDto>> CreateAsync(int userId, SaveAddressDto dto, CancellationToken ct = default);
        Task<ServiceResult<AddressDto>> UpdateAsync(int userId, int id, SaveAddressDto dto, CancellationToken ct = default);
        Task<ServiceResult<bool>> DeleteAsync(int userId, int id, CancellationToken ct = default);
        Task<ServiceResult<bool>> SetDefaultAsync(int userId, int id, CancellationToken ct = default);
    }

    /// <summary>Address book scoped to its owner. All mutations use UserId in the lookup.</summary>
    public class AddressService : IAddressService
    {
        private const int MaxAddressesPerUser = 20;
        private readonly AppDbContext _context;

        public AddressService(AppDbContext context) => _context = context;

        private static AddressDto Map(UserAddress a) => new()
        {
            Id = a.Id,
            Label = a.Label,
            FullName = a.FullName,
            PhoneNumber = a.PhoneNumber,
            Line1 = a.Line1,
            City = a.City,
            Country = a.Country,
            PostalCode = a.PostalCode,
            IsDefault = a.IsDefault
        };

        public async Task<List<AddressDto>> GetAllAsync(int userId, CancellationToken ct = default)
        {
            return await _context.UserAddresses
                .AsNoTracking()
                .Where(a => a.UserId == userId)
                .OrderByDescending(a => a.IsDefault)
                .ThenByDescending(a => a.UpdatedAt)
                .Select(a => new AddressDto
                {
                    Id = a.Id,
                    Label = a.Label,
                    FullName = a.FullName,
                    PhoneNumber = a.PhoneNumber,
                    Line1 = a.Line1,
                    City = a.City,
                    Country = a.Country,
                    PostalCode = a.PostalCode,
                    IsDefault = a.IsDefault
                })
                .ToListAsync(ct);
        }

        public async Task<ServiceResult<AddressDto>> CreateAsync(int userId, SaveAddressDto dto, CancellationToken ct = default)
        {
            var count = await _context.UserAddresses.CountAsync(a => a.UserId == userId, ct);
            if (count >= MaxAddressesPerUser)
                return ServiceResult<AddressDto>.Fail("ADDRESS_LIMIT", $"You can save up to {MaxAddressesPerUser} addresses.");

            var makeDefault = dto.IsDefault || count == 0;
            if (makeDefault)
                await ClearDefaultAsync(userId, ct);

            var now = DateTime.UtcNow;
            var address = new UserAddress
            {
                UserId = userId,
                Label = dto.Label.Trim(),
                FullName = dto.FullName.Trim(),
                PhoneNumber = string.IsNullOrWhiteSpace(dto.PhoneNumber) ? null : dto.PhoneNumber.Trim(),
                Line1 = dto.Line1.Trim(),
                City = dto.City.Trim(),
                Country = dto.Country.Trim(),
                PostalCode = dto.PostalCode.Trim(),
                IsDefault = makeDefault,
                CreatedAt = now,
                UpdatedAt = now
            };
            _context.UserAddresses.Add(address);
            await _context.SaveChangesAsync(ct);
            return ServiceResult<AddressDto>.SuccessResult(Map(address), "Address saved");
        }

        public async Task<ServiceResult<AddressDto>> UpdateAsync(int userId, int id, SaveAddressDto dto, CancellationToken ct = default)
        {
            var address = await _context.UserAddresses.FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, ct);
            if (address == null)
                return ServiceResult<AddressDto>.Fail("NOT_FOUND", "Address not found.");

            if (dto.IsDefault && !address.IsDefault)
                await ClearDefaultAsync(userId, ct);

            address.Label = dto.Label.Trim();
            address.FullName = dto.FullName.Trim();
            address.PhoneNumber = string.IsNullOrWhiteSpace(dto.PhoneNumber) ? null : dto.PhoneNumber.Trim();
            address.Line1 = dto.Line1.Trim();
            address.City = dto.City.Trim();
            address.Country = dto.Country.Trim();
            address.PostalCode = dto.PostalCode.Trim();
            address.IsDefault = dto.IsDefault || address.IsDefault;
            address.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync(ct);
            return ServiceResult<AddressDto>.SuccessResult(Map(address), "Address updated");
        }

        public async Task<ServiceResult<bool>> DeleteAsync(int userId, int id, CancellationToken ct = default)
        {
            var address = await _context.UserAddresses.FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, ct);
            if (address == null)
                return ServiceResult<bool>.Fail("NOT_FOUND", "Address not found.");

            var wasDefault = address.IsDefault;
            _context.UserAddresses.Remove(address);
            await _context.SaveChangesAsync(ct);

            if (wasDefault)
            {
                var next = await _context.UserAddresses
                    .Where(a => a.UserId == userId)
                    .OrderByDescending(a => a.UpdatedAt)
                    .FirstOrDefaultAsync(ct);
                if (next != null)
                {
                    next.IsDefault = true;
                    next.UpdatedAt = DateTime.UtcNow;
                    await _context.SaveChangesAsync(ct);
                }
            }

            return ServiceResult<bool>.SuccessResult(true, "Address deleted");
        }

        public async Task<ServiceResult<bool>> SetDefaultAsync(int userId, int id, CancellationToken ct = default)
        {
            // SQL Server is configured with EnableRetryOnFailure, so every user-initiated
            // transaction has to run through the provider's execution strategy.
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await _context.Database.BeginTransactionAsync(ct);
                var address = await _context.UserAddresses.FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, ct);
                if (address == null)
                    return ServiceResult<bool>.Fail("NOT_FOUND", "Address not found.");

                await _context.UserAddresses
                    .Where(a => a.UserId == userId && a.Id != id && a.IsDefault)
                    .ExecuteUpdateAsync(s => s.SetProperty(a => a.IsDefault, false), ct);
                address.IsDefault = true;
                address.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return ServiceResult<bool>.SuccessResult(true, "Default address updated");
            });
        }

        private Task ClearDefaultAsync(int userId, CancellationToken ct) =>
            _context.UserAddresses
                .Where(a => a.UserId == userId && a.IsDefault)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.IsDefault, false), ct);
    }
}
