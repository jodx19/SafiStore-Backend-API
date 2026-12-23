namespace SafiStore.Api.Models.Domain
{
    /// <summary>Saved shipping address that belongs to a single customer.</summary>
    public class UserAddress
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string Label { get; set; } = "Home";
        public string FullName { get; set; } = string.Empty;
        public string? PhoneNumber { get; set; }
        public string Line1 { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string Country { get; set; } = string.Empty;
        public string PostalCode { get; set; } = string.Empty;
        public bool IsDefault { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
        public ApplicationUser User { get; set; } = null!;
    }
}
