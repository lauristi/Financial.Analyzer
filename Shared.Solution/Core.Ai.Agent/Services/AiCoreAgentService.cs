using Core.Ai.Agent.Models;
using Core.Ai.Agent.Protocols;
using Core.Ai.Agent.Services.Interfaces;
using Core.IA.Agente.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Core.Ai.Agent.Services
{
    /// <summary>
    /// Orquestrador único do Hub Core.Ai.Agent:
    /// 1) Resolve o <see cref="AiModelProfile"/> (Local ou Cloud) pelo nome informado ou pelo ActiveProfile;
    /// 2) Seleciona o <see cref="IAiProtocolClient"/> correspondente (Ollama, Gemini ou OpenAI);
    /// 3) Executa health-check fail-fast antes de enviar o lote;
    /// 4) Higieniza cercas Markdown e desserializa a resposta JSON para <typeparamref name="TOut"/>.
    /// </summary>
    public class AiCoreAgentService : IAiCoreAgentService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private static readonly Regex MarkdownJsonFenceRegex = new(
            @"^```(?:json)?\s*|\s*```$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex JsonArrayRegex = new(
            @"\[.*\]",
            RegexOptions.Singleline | RegexOptions.Compiled);

        private readonly AiSettings _settings;
        private readonly IReadOnlyDictionary<string, IAiProtocolClient> _protocols;
        private readonly ILogger<AiCoreAgentService> _logger;

        public AiCoreAgentService(
            IOptions<AiSettings> aiSettingsOptions,
            IEnumerable<IAiProtocolClient> protocolClients,
            ILogger<AiCoreAgentService> logger)
        {
            _settings = aiSettingsOptions?.Value ?? throw new ArgumentNullException(nameof(aiSettingsOptions));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));

            _protocols = (protocolClients ?? throw new ArgumentNullException(nameof(protocolClients)))
                .ToDictionary(p => p.ProtocolName, StringComparer.OrdinalIgnoreCase);
        }

        public async Task<AiAgentResponse<TOut>> ProcessBatchAsync<TIn, TOut>(
            IEnumerable<TIn> inputs,
            string systemPrompt,
            Func<TIn, string> textExtractor,
            CancellationToken cancellationToken = default,
            string? profileName = null) where TOut : class
        {
            var response = new AiAgentResponse<TOut>();
            string resolvedProfileName = profileName ?? _settings.ActiveProfile ?? _settings.Provider;

            try
            {
                var inputList = inputs?.ToList() ?? new List<TIn>();
                if (inputList.Count == 0)
                {
                    response.IsSuccess = true;
                    return response;
                }

                // 1. Resolve o perfil compartimentado do modelo (Local ou Cloud)
                (resolvedProfileName, AiModelProfile profile) = _settings.ResolveProfile(profileName);

                // 2. Localiza o cliente de protocolo correspondente (Ollama, Gemini, OpenAI)
                if (!_protocols.TryGetValue(profile.Protocol, out IAiProtocolClient? protocolClient))
                {
                    throw new NotSupportedException(
                        $"Protocolo '{profile.Protocol}' do perfil '{resolvedProfileName}' não é suportado. " +
                        $"Protocolos disponíveis: {string.Join(", ", _protocols.Keys)}.");
                }

                // 3. Fail-Fast: evita espera prolongada quando o servidor local ou API externa estiver indisponível
                bool isAvailable = await protocolClient.IsAvailableAsync(profile, cancellationToken);
                if (!isAvailable)
                {
                    _logger.LogWarning(
                        "Perfil de IA '{Profile}' ({Deployment}/{Protocol}) indisponível no health-check rápido.",
                        resolvedProfileName, profile.Deployment, profile.Protocol);

                    response.IsSuccess = false;
                    response.FailureReason = AiFailureReason.Unavailable;
                    response.ErrorMessage = $"Motor de IA '{resolvedProfileName}' ({profile.Deployment}) indisponível no momento. Processado apenas com regras locais.";
                    return response;
                }

                // 4. Monta o lote numerado preservando a ordem para correspondência posicional
                var extractedTexts = inputList.Select(textExtractor);
                string formattedUserPrompt = string.Join("\n", extractedTexts.Select((text, index) => $"{index + 1}. {text}"));

                // 5. Envia ao protocolo selecionado aplicando todas as regras do perfil
                string rawTextResult = await protocolClient.SendPromptAsync(profile, systemPrompt, formattedUserPrompt, cancellationToken);

                if (string.IsNullOrWhiteSpace(rawTextResult))
                    throw new InvalidOperationException("O modelo de IA retornou uma resposta vazia.");

                // 6. Higieniza Markdown e isola o array JSON antes de desserializar
                string cleanJson = ExtractJsonArray(rawTextResult);
                var deserialized = JsonSerializer.Deserialize<List<TOut>>(cleanJson, JsonOptions);

                response.Data = deserialized ?? new List<TOut>();
                response.IsSuccess = true;
                response.FailureReason = AiFailureReason.None;
            }
            catch (TimeoutException timeoutEx)
            {
                _logger.LogWarning(timeoutEx, "Timeout no perfil de IA '{Profile}'.", resolvedProfileName);
                response.IsSuccess = false;
                response.FailureReason = AiFailureReason.Timeout;
                response.ErrorMessage = timeoutEx.Message;
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                _logger.LogError(ex, "Erro de configuração no perfil de IA '{Profile}'.", resolvedProfileName);
                response.IsSuccess = false;
                response.FailureReason = AiFailureReason.ConfigurationError;
                response.ErrorMessage = ex.Message;
            }
            catch (JsonException jsonEx)
            {
                _logger.LogError(jsonEx, "Falha ao desserializar JSON da IA no perfil '{Profile}'.", resolvedProfileName);
                response.IsSuccess = false;
                response.FailureReason = AiFailureReason.DeserializationError;
                response.ErrorMessage = $"Falha ao converter a resposta JSON da IA para {typeof(TOut).Name}: {jsonEx.Message}";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erro operacional no perfil de IA '{Profile}'.", resolvedProfileName);
                response.IsSuccess = false;
                response.FailureReason = AiFailureReason.ProviderError;
                response.ErrorMessage = $"Erro operacional no processamento de IA: {ex.Message}";
            }

            return response;
        }

        private static string ExtractJsonArray(string rawText)
        {
            string withoutFence = MarkdownJsonFenceRegex.Replace(rawText.Trim(), string.Empty).Trim();
            var arrayMatch = JsonArrayRegex.Match(withoutFence);
            return arrayMatch.Success ? arrayMatch.Value.Trim() : withoutFence;
        }
    }
}
