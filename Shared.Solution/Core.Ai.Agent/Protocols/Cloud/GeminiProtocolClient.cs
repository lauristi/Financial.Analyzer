using Core.IA.Agente.Configuration;
using Microsoft.Extensions.Logging;
using System.Text;
using System.Text.Json;

namespace Core.Ai.Agent.Protocols.Cloud
{
    /// <summary>
    /// Protocolo de nuvem para a API REST do Google Gemini (autenticação via API Key).
    /// </summary>
    internal sealed class GeminiProtocolClient : IAiProtocolClient
    {
        private const string DefaultBaseEndpoint = "https://generativelanguage.googleapis.com/v1beta/models";
        private const string DefaultModel = "gemini-1.5-flash";
        private static readonly TimeSpan HealthCheckTimeout = TimeSpan.FromSeconds(3);

        private readonly HttpClient _httpClient;
        private readonly ILogger<GeminiProtocolClient> _logger;

        public string ProtocolName => "Gemini";
        public AiDeploymentMode DeploymentMode => AiDeploymentMode.Cloud;

        public GeminiProtocolClient(HttpClient httpClient, ILogger<GeminiProtocolClient> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        public async Task<bool> IsAvailableAsync(AiModelProfile profile, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(profile.ApiKey))
                return false;

            string model = ResolveModel(profile);
            string probeUrl = $"{ResolveBaseEndpoint(profile)}/{model}?key={profile.ApiKey}";

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(HealthCheckTimeout);

            try
            {
                using var response = await _httpClient.GetAsync(probeUrl, cts.Token);
                return response.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Health-check Cloud/Gemini falhou: {Message}", ex.Message);
                return false;
            }
        }

        public async Task<string> SendPromptAsync(
            AiModelProfile profile,
            string systemPrompt,
            string userPrompt,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(profile.ApiKey))
                throw new InvalidOperationException("ApiKey não configurada para o perfil Cloud/Gemini.");

            string model = ResolveModel(profile);
            int timeoutSeconds = profile.TimeoutSeconds > 0 ? profile.TimeoutSeconds : 30;
            string url = $"{ResolveBaseEndpoint(profile)}/{model}:generateContent?key={profile.ApiKey}";

            var requestBody = new
            {
                systemInstruction = new
                {
                    parts = new[] { new { text = systemPrompt } }
                },
                contents = new[]
                {
                    new { parts = new[] { new { text = userPrompt } } }
                },
                generationConfig = new
                {
                    temperature = profile.Temperature,
                    responseMimeType = "application/json"
                }
            };

            string jsonPayload = JsonSerializer.Serialize(requestBody);
            using var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linkedCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            try
            {
                _logger.LogInformation("[CLOUD/Gemini] Enviando lote -> Modelo: {Model} | Timeout: {Timeout}s", model, timeoutSeconds);

                using var response = await _httpClient.PostAsync(url, content, linkedCts.Token);
                response.EnsureSuccessStatusCode();

                string jsonResponse = await response.Content.ReadAsStringAsync(linkedCts.Token);

                using var doc = JsonDocument.Parse(jsonResponse);
                string? text = doc.RootElement
                    .GetProperty("candidates")[0]
                    .GetProperty("content")
                    .GetProperty("parts")[0]
                    .GetProperty("text")
                    .GetString();

                return string.IsNullOrWhiteSpace(text) ? "[]" : text.Trim();
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"A requisição Cloud/Gemini ({model}) expirou após {timeoutSeconds}s.");
            }
            catch (Exception ex)
            {
                throw new Exception($"Erro na comunicação Cloud/Gemini ({model}): {ex.Message}", ex);
            }
        }

        private static string ResolveModel(AiModelProfile profile)
            => string.IsNullOrWhiteSpace(profile.Model) ? DefaultModel : profile.Model.Trim();

        private static string ResolveBaseEndpoint(AiModelProfile profile)
            => string.IsNullOrWhiteSpace(profile.Endpoint) ? DefaultBaseEndpoint : profile.Endpoint.TrimEnd('/');
    }
}
