namespace SafiStore.Api.Infrastructure.Services.Ai
{
    public enum AiUserRole
    {
        Guest = 0,
        Customer = 1,
        Admin = 2
    }

    /// <summary>
    /// Caller identity for the AI assistant. It must be derived exclusively from validated
    /// server-side JWT claims; never from request bodies or client-supplied role flags.
    /// </summary>
    public sealed record AiCallerContext(AiUserRole Role = AiUserRole.Guest, int? UserId = null)
    {
        public static AiCallerContext Guest { get; } = new(AiUserRole.Guest, null);

        public bool IsAdmin => Role == AiUserRole.Admin;
        public bool IsCustomer => Role == AiUserRole.Customer;
        public bool IsGuest => Role == AiUserRole.Guest;
        public bool IsAuthenticated => Role != AiUserRole.Guest;
    }
}
