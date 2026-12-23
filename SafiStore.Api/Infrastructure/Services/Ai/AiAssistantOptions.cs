namespace SafiStore.Api.Infrastructure.Services.Ai
{
    /// <summary>
    /// Configuration for the OpenAI-compatible assistant provider.
    /// Secrets (ApiKey) must come from environment variables / User Secrets, never appsettings.json.
    /// </summary>
    public class AiAssistantOptions
    {
        public const string SectionName = "AiAssistant";

        public string Provider { get; set; } = "OpenAI-Compatible";
        public string BaseUrl { get; set; } = "https://api.openai.com/v1";
        public string Model { get; set; } = "gpt-4o-mini";
        public string? ApiKey { get; set; }
        public string? FallbackModel { get; set; }
        public int TimeoutSeconds { get; set; } = 20;
        public int MaxTokens { get; set; } = 500;
        public double Temperature { get; set; } = 0.25;

        public string ResolveApiKey() =>
            !string.IsNullOrWhiteSpace(ApiKey)
                ? ApiKey!
                : Environment.GetEnvironmentVariable("AiAssistant__ApiKey")
                  ?? Environment.GetEnvironmentVariable("AI_API_KEY")
                  ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY")
                  ?? string.Empty;
    }
}
