using Core.IA.Agente.Configuration;
using Microsoft.Extensions.Logging;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Core.Ai.Agent.Protocols.Local
{
    /// <summary>
    /// Protocolo unificado para QUALQUER modelo local hospedado no Ollama (DeepSeek, Qwen, Phi3, Llama, etc.).
    /// Utiliza HTTP puro (/api/tags e /api/chat) sem dependência de bibliotecas externas pesadas,
    /// aplicando automaticamente o <see cref="LocalGpuTuning"/> configurado para otimizar GPUs de 6 GB VRAM.
    /// </summary>
    internal sealed class OllamaProtocolClient : IAiProtocolClient
    {
        private const string DefaultEndpoint = "http://localhost:11434";
        private static readonly TimeSpan HealthCheckTimeout = TimeSpan.FromSeconds(2);
        private static readonly Regex ThinkTagRegex = new(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.Compiled);

        private readonly HttpClient _httpClient;
        private readonly ILogger<OllamaProtocolClient> _logger;

        public string ProtocolName => "Ollama";
        public AiDeploymentMode DeploymentMode => AiDeploymentMode.Local;

        public OllamaProtocolClient(HttpClient httpClient, ILogger<OllamaProtocolClient> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        public async Task<bool> IsAvailableAsync(AiModelProfile profile, CancellationToken cancellationToken = default)
        {
            string baseUri = ResolveEndpoint(profile);
            string probeUrl = $"{baseUri}/api/tags";

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(HealthCheckTimeout);

            try
            {
                using var response = await _httpClient.GetAsync(probeUrl, cts.Token);
                if (!response.IsSuccessStatusCode)
                    return false;

                if (string.IsNullOrWhiteSpace(profile.Model))
                    return true;

                // Valida também que o modelo configurado realmente está baixado no servidor Ollama
                string body = await response.Content.ReadAsStringAsync(cts.Token);
                return body.Contains(profile.Model.Trim(), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Servidor Ollama local ({Endpoint}) indisponível no health-check: {Message}", probeUrl, ex.Message);
                return false;
            }
        }

        public async Task<string> SendPromptAsync(
            AiModelProfile profile,
            string systemPrompt,
            string userPrompt,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(profile.Model))
                throw new InvalidOperationException("O nome do modelo local (Model) não foi informado no perfil Ollama.");

            var tuning = profile.LocalTuning ?? new LocalGpuTuning();
            int timeoutSeconds = profile.TimeoutSeconds > 0 ? profile.TimeoutSeconds : 60;
            int numCtx = tuning.NumCtx > 0 ? tuning.NumCtx : 4096;
            string keepAlive = string.IsNullOrWhiteSpace(tuning.KeepAlive) ? "5m" : tuning.KeepAlive.Trim();
            string endpoint = $"{ResolveEndpoint(profile)}/api/chat";

            var options = new Dictionary<string, object>
            {
                ["temperature"] = profile.Temperature,
                ["num_ctx"] = numCtx
            };

            if (tuning.NumPredict.HasValue && tuning.NumPredict.Value > 0)
            {
                options["num_predict"] = tuning.NumPredict.Value;
            }

            var requestBody = new Dictionary<string, object>
            {
                ["model"] = profile.Model.Trim(),
                ["messages"] = new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                },
                ["stream"] = false,
                ["keep_alive"] = keepAlive,
                ["options"] = options
            };

            if (tuning.DisableThinking)
            {
                requestBody["think"] = false;
            }

            string jsonPayload = JsonSerializer.Serialize(requestBody);
            using var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linkedCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            try
            {
                _logger.LogInformation(
                    "[LOCAL/Ollama] Enviando lote -> Modelo: {Model} | num_ctx: {NumCtx} | Timeout: {Timeout}s | Endpoint: {Endpoint}",
                    profile.Model, numCtx, timeoutSeconds, endpoint);

                using var response = await _httpClient.PostAsync(endpoint, content, linkedCts.Token);
                response.EnsureSuccessStatusCode();

                string jsonResponse = await response.Content.ReadAsStringAsync(linkedCts.Token);

                using var doc = JsonDocument.Parse(jsonResponse);
                string? text = doc.RootElement.TryGetProperty("message", out var msgEl) &&
                               msgEl.TryGetProperty("content", out var contentEl)
                    ? contentEl.GetString()
                    : null;

                if (string.IsNullOrWhiteSpace(text))
                    return "[]";

                return tuning.StripThinkTags
                    ? ThinkTagRegex.Replace(text, string.Empty).Trim()
                    : text.Trim();
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"A requisição local para o modelo '{profile.Model}' expirou após {timeoutSeconds}s.");
            }
            catch (Exception ex)
            {
                throw new Exception($"Falha na comunicação com o servidor Ollama local ({profile.Model}): {ex.Message}", ex);
            }
        }

        private static string ResolveEndpoint(AiModelProfile profile)
            => string.IsNullOrWhiteSpace(profile.Endpoint) ? DefaultEndpoint : profile.Endpoint.TrimEnd('/');
    }
}
