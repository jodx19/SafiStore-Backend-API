namespace SafiStore.Api.Models.Domain
{
    /// <summary>Canonical order status values and the allowed lifecycle transitions.</summary>
    public static class OrderStatuses
    {
        public const string Pending = "Pending";
        public const string Processing = "Processing";
        public const string Shipped = "Shipped";
        public const string Delivered = "Delivered";
        public const string Cancelled = "Cancelled";

        /// <summary>Legacy status persisted by early builds; treated as <see cref="Pending"/>.</summary>
        public const string LegacyConfirmed = "confirmed";

        public static readonly IReadOnlyList<string> All = new[]
        {
            Pending, Processing, Shipped, Delivered, Cancelled
        };

        private static readonly IReadOnlyDictionary<string, string> Aliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [LegacyConfirmed] = Pending
            };

        private static readonly IReadOnlyDictionary<string, string[]> Transitions =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                [Pending] = new[] { Processing, Shipped, Cancelled },
                [Processing] = new[] { Shipped, Cancelled },
                [Shipped] = new[] { Delivered },
                [Delivered] = Array.Empty<string>(),
                [Cancelled] = Array.Empty<string>()
            };

        public static string? Normalize(string? status)
        {
            if (string.IsNullOrWhiteSpace(status)) return null;
            var trimmed = status.Trim();
            if (Aliases.TryGetValue(trimmed, out var alias)) return alias;
            return All.FirstOrDefault(s => string.Equals(s, trimmed, StringComparison.OrdinalIgnoreCase));
        }

        public static bool CanTransition(string from, string to)
        {
            var normalizedFrom = Normalize(from);
            var normalizedTo = Normalize(to);
            if (normalizedFrom == null || normalizedTo == null) return false;
            if (normalizedFrom == normalizedTo) return true;
            return Transitions[normalizedFrom].Contains(normalizedTo, StringComparer.OrdinalIgnoreCase);
        }

        public static bool IsTerminal(string status)
        {
            var normalized = Normalize(status);
            return normalized is Delivered or Cancelled;
        }
    }

    /// <summary>Server-side pricing rules. Mirrored by the Angular cart selector for display only.</summary>
    public static class PricingRules
    {
        public const decimal TaxRate = 0.10m;
        public const decimal StandardShipping = 10m;
        public const decimal ExpressShipping = 15m;
        public const string StandardMethod = "standard";
        public const string ExpressMethod = "express";

        public static decimal RoundMoney(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        public static decimal ShippingFor(string? method, decimal subtotal) =>
            subtotal <= 0 ? 0m : string.Equals(method, ExpressMethod, StringComparison.OrdinalIgnoreCase)
                ? ExpressShipping
                : StandardShipping;

        public static (decimal Subtotal, decimal Discount, decimal Tax, decimal Shipping, decimal Total) Totals(
            decimal subtotal, decimal discount, string? shippingMethod)
        {
            subtotal = RoundMoney(subtotal);
            discount = Math.Min(RoundMoney(discount), subtotal);
            var taxable = subtotal - discount;
            var tax = RoundMoney(taxable * TaxRate);
            var shipping = ShippingFor(shippingMethod, subtotal);
            var total = RoundMoney(taxable + tax + shipping);
            return (subtotal, discount, tax, shipping, total);
        }
    }
}
