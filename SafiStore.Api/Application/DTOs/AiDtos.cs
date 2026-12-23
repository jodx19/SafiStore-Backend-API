using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SafiStore.Api.Application.DTOs
{
    public class AiChatRequestDto
    {
        [Required]
        [StringLength(1000, MinimumLength = 1)]
        public string Message { get; set; } = string.Empty;

        /// <summary>Optional UI language hint: "en" or "ar". Auto-detected from the message when omitted.</summary>
        [RegularExpression("^(en|ar)$", ErrorMessage = "Language must be 'en' or 'ar'.")]
        public string? Language { get; set; }
    }

    public class AiChatResponseDto
    {
        /// <summary>Assistant answer text (English or Arabic).</summary>
        public string Reply { get; set; } = string.Empty;

        /// <summary>Explicit answer-source tag: "ai" | "database" | "guide".</summary>
        public string Source { get; set; } = "guide";

        public string Language { get; set; } = "en";
        public string Provider { get; set; } = string.Empty;
        public string? Model { get; set; }
        public bool Grounded { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
        public List<string> SuggestedQuestions { get; set; } = new();
    }

    public class AiDiagnosticsDto
    {
        public string Provider { get; set; } = string.Empty;
        public string BaseUrl { get; set; } = string.Empty;
        public string ConfiguredModel { get; set; } = string.Empty;
        public string? EffectiveModel { get; set; }
        public string? DiscoveredModel { get; set; }
        public bool ApiKeyConfigured { get; set; }
        public int TimeoutSeconds { get; set; }
        public int MaxTokens { get; set; }
        public int SnapshotProductCount { get; set; }
        public int SnapshotCategoryCount { get; set; }
        public string? LastSource { get; set; }
        public string? LastFallbackReason { get; set; }
        public string? LastModel { get; set; }
        public long? LastDurationMs { get; set; }
        public DateTime? LastCallAtUtc { get; set; }
        public bool GroundingIncludesPii { get; set; } = false;
        public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
    }
}
