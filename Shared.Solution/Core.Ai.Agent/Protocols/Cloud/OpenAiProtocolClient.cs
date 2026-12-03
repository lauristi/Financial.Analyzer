using Core.IA.Agente.Configuration;
using Microsoft.Extensions.Logging;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Core.Ai.Agent.Protocols.Cloud
{
    /// <summary>
    /// Protocolo de nuvem compatível com OpenAI / GPT (/v1/chat/completions via Bearer API Key).
    /// Também suporta provedores compatíveis com o padrão OpenAI (Groq, DeepSeek Cloud, OpenRouter)
    /// bastando alterar o campo <see cref="AiModelProfile.Endpoint"/> no perfil.
    /// </summary>
    internal sealed class OpenAiProtocolClient : IAiProtocolClient
    {
        private const string DefaultBaseEndpoint = "https://api.openai.com/v1";
        private const string DefaultModel = "gpt-4o-mini";
        private static readonly TimeSpan HealthCheckTimeout = TimeSpan.FromSeconds(3);

        private readonly HttpClient _httpClient;
        private readonly ILogger<OpenAiProtocolClient> _logger;

        public string ProtocolName => "OpenAI";
        public AiDeploymentMode DeploymentMode => AiDeploymentMode.Cloud;

        public OpenAiProtocolClient(HttpClient httpClient, ILogger<OpenAiProtocolClient> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        public async Task<bool> IsAvailableAsync(AiModelProfile profile, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(profile.ApiKey))
                return false;

            string probeUrl = $"{ResolveBaseEndpoint(profile)}/models";

            using var request = new HttpRequestMessage(HttpMethod.Get, probeUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", profile.ApiKey);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(HealthCheckTimeout);

            try
            {
                using var response = await _httpClient.SendAsync(request, cts.Token);
                return response.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Health-check Cloud/OpenAI falhou: {Message}", ex.Message);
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
                throw new InvalidOperationException("ApiKey não configurada para o perfil Cloud/OpenAI.");

            string model = string.IsNullOrWhiteSpace(profile.Model) ? DefaultModel : profile.Model.Trim();
            int timeoutSeconds = profile.TimeoutSeconds > 0 ? profile.TimeoutSeconds : 30;
            string url = $"{ResolveBaseEndpoint(profile)}/chat/completions";

            var requestBody = new
            {
                model,
                temperature = profile.Temperature,
                messages = new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                }
            };

            string jsonPayload = JsonSerializer.Serialize(requestBody);
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json")
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", profile.ApiKey);

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linkedCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            try
            {
                _logger.LogInformation("[CLOUD/OpenAI] Enviando lote -> Modelo: {Model} | Timeout: {Timeout}s", model, timeoutSeconds);

                using var response = await _httpClient.SendAsync(request, linkedCts.Token);
                response.EnsureSuccessStatusCode();

                string jsonResponse = await response.Content.ReadAsStringAsync(linkedCts.Token);

                using var doc = JsonDocument.Parse(jsonResponse);
                string? text = doc.RootElement
                    .GetProperty("choices")[0]
                    .GetProperty("message")
                    .GetProperty("content")
                    .GetString();

                return string.IsNullOrWhiteSpace(text) ? "[]" : text.Trim();
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"A requisição Cloud/OpenAI ({model}) expirou após {timeoutSeconds}s.");
            }
            catch (Exception ex)
            {
                throw new Exception($"Erro na comunicação Cloud/OpenAI ({model}): {ex.Message}", ex);
            }
        }

        private static string ResolveBaseEndpoint(AiModelProfile profile)
            => string.IsNullOrWhiteSpace(profile.Endpoint) ? DefaultBaseEndpoint : profile.Endpoint.TrimEnd('/');
    }
}
