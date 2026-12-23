namespace SafiStore.Api.Infrastructure.Services.Ai
{
    /// <summary>Thread-safe singleton capturing non-sensitive runtime diagnostics for the AI provider.</summary>
    public class AiDiagnosticsState
    {
        private readonly object _gate = new();

        public string? DiscoveredModel { get; private set; }
        public string? EffectiveModel { get; private set; }
        public string? LastSource { get; private set; }
        public string? LastFallbackReason { get; private set; }
        public string? LastModel { get; private set; }
        public long? LastDurationMs { get; private set; }
        public DateTime? LastCallAtUtc { get; private set; }

        public void RecordDiscoveredModel(string model)
        {
            lock (_gate)
            {
                DiscoveredModel = model;
                EffectiveModel = model;
            }
        }

        public void RecordCall(string source, string? model, string? fallbackReason, long durationMs)
        {
            lock (_gate)
            {
                LastSource = source;
                LastModel = model;
                LastFallbackReason = fallbackReason;
                LastDurationMs = durationMs;
                LastCallAtUtc = DateTime.UtcNow;
                if (!string.IsNullOrWhiteSpace(model) && source == "ai")
                    EffectiveModel = model;
            }
        }
    }
}
