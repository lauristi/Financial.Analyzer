namespace Core.IA.Agente.Configuration;

/// <summary>
/// Diferencia explicitamente modelos executados em hardware local (GPU/Ollama)
/// de modelos consumidos na nuvem via API Key (Gemini, OpenAI/GPT).
/// </summary>
public enum AiDeploymentMode
{
    Local = 0,
    Cloud = 1
}

/// <summary>
/// Configuração centralizada do Hub Universal Core.Ai.Agent (seção "AiSettings").
///
/// FORMATO RECOMENDADO (Perfis compartimentados):
/// - ActiveProfile: nome do perfil padrão (ex.: "DeepSeekLocal", "QwenLocal", "GeminiFlash", "Gpt4oMini").
/// - Profiles: dicionário onde cada modelo define seu modo (Local/Cloud), protocolo e parâmetros específicos.
///
/// RETROCOMPATIBILIDADE:
/// Caso "Profiles" não seja informado, as seções legadas (Provider + DeepSeekLocal / OllamaLocal / Gemini)
/// são convertidas automaticamente em memória para não quebrar projetos ou servidores existentes.
/// </summary>
public class AiSettings
{
    public const string SectionName = "AiSettings";

    /// <summary>
    /// Nome do perfil ativo por padrão quando o chamador não informa um profileName específico.
    /// </summary>
    public string ActiveProfile { get; set; } = string.Empty;

    /// <summary>
    /// Catálogo de perfis de modelos compartimentados (Local e Cloud).
    /// </summary>
    public Dictionary<string, AiModelProfile> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    #region Propriedades Legadas (Retrocompatibilidade com appsettings.Secrets.json antigo)

    public string Provider { get; set; } = string.Empty;
    public GeminiSettings Gemini { get; set; } = new();
    public OllamaLocalSettings OllamaLocal { get; set; } = new();
    public DeepSeekLocalSettings DeepSeekLocal { get; set; } = new();

    #endregion Propriedades Legadas

    /// <summary>
    /// Resolve o perfil de modelo solicitado (ou o ativo), aplicando fallback automático para o formato legado.
    /// </summary>
    public (string ProfileName, AiModelProfile Profile) ResolveProfile(string? requestedProfileName = null)
    {
        string targetName = !string.IsNullOrWhiteSpace(requestedProfileName)
            ? requestedProfileName.Trim()
            : !string.IsNullOrWhiteSpace(ActiveProfile)
                ? ActiveProfile.Trim()
                : Provider.Trim();

        if (string.IsNullOrWhiteSpace(targetName))
        {
            throw new InvalidOperationException(
                "Nenhum perfil de IA foi configurado (defina AiSettings:ActiveProfile ou AiSettings:Provider).");
        }

        // 1. Tenta localizar no dicionário moderno de perfis (case-insensitive)
        var match = Profiles.FirstOrDefault(kv =>
            kv.Key.Equals(targetName, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrEmpty(match.Key) && match.Value != null)
        {
            return (match.Key, match.Value);
        }

        // 2. Fallback retrocompatível para o formato legado (DeepSeekLocal / Ollama / Gemini)
        AiModelProfile? legacyProfile = BuildLegacyProfile(targetName);
        if (legacyProfile != null)
        {
            return (targetName, legacyProfile);
        }

        string available = Profiles.Count > 0
            ? string.Join(", ", Profiles.Keys.OrderBy(k => k))
            : "DeepSeekLocal, OllamaLocal, Gemini";

        throw new NotSupportedException(
            $"Perfil de IA '{targetName}' não encontrado em AiSettings. Perfis disponíveis: {available}.");
    }

    private AiModelProfile? BuildLegacyProfile(string name)
    {
        switch (name.Trim().ToLowerInvariant())
        {
            case "deepseeklocal":
                return new AiModelProfile
                {
                    Deployment = AiDeploymentMode.Local,
                    Protocol = "Ollama",
                    Endpoint = string.IsNullOrWhiteSpace(DeepSeekLocal.Uri) ? "http://localhost:11434" : DeepSeekLocal.Uri,
                    Model = string.IsNullOrWhiteSpace(DeepSeekLocal.Model) ? "deepseek-r1:8b" : DeepSeekLocal.Model,
                    TimeoutSeconds = DeepSeekLocal.TimeoutSeconds > 0 ? DeepSeekLocal.TimeoutSeconds : 90,
                    LocalTuning = new LocalGpuTuning
                    {
                        NumCtx = 4096,
                        KeepAlive = string.IsNullOrWhiteSpace(DeepSeekLocal.KeepAlive) ? "5m" : DeepSeekLocal.KeepAlive,
                        DisableThinking = true,
                        StripThinkTags = true
                    }
                };

            case "ollama":
            case "ollamalocal":
                return new AiModelProfile
                {
                    Deployment = AiDeploymentMode.Local,
                    Protocol = "Ollama",
                    Endpoint = string.IsNullOrWhiteSpace(OllamaLocal.Uri) ? "http://localhost:11434" : OllamaLocal.Uri,
                    Model = string.IsNullOrWhiteSpace(OllamaLocal.Model) ? "phi3:mini" : OllamaLocal.Model,
                    TimeoutSeconds = OllamaLocal.TimeoutSeconds > 0 ? OllamaLocal.TimeoutSeconds : 30,
                    LocalTuning = new LocalGpuTuning
                    {
                        NumCtx = 4096,
                        KeepAlive = "5m",
                        DisableThinking = false,
                        StripThinkTags = false
                    }
                };

            case "gemini":
                return new AiModelProfile
                {
                    Deployment = AiDeploymentMode.Cloud,
                    Protocol = "Gemini",
                    ApiKey = Gemini.ApiKey,
                    Model = string.IsNullOrWhiteSpace(Gemini.Model) ? "gemini-1.5-flash" : Gemini.Model,
                    TimeoutSeconds = Gemini.TimeoutSeconds > 0 ? Gemini.TimeoutSeconds : 30
                };

            default:
                return null;
        }
    }
}

/// <summary>
/// Encapsula todas as particularidades de um único modelo (seja local ou em nuvem).
/// </summary>
public class AiModelProfile
{
    /// <summary>
    /// Define se o modelo roda localmente (Local) ou via API externa (Cloud).
    /// </summary>
    public AiDeploymentMode Deployment { get; set; } = AiDeploymentMode.Local;

    /// <summary>
    /// Protocolo de comunicação: "Ollama" (Local), "Gemini" (Cloud) ou "OpenAI" (Cloud / GPT).
    /// </summary>
    public string Protocol { get; set; } = "Ollama";

    /// <summary>
    /// Nome exato do modelo no provedor (ex.: "deepseek-r1:8b", "qwen2.5-coder:7b", "gemini-1.5-flash", "gpt-4o-mini").
    /// </summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>
    /// URL base do serviço (obrigatória para Ollama; opcional para Cloud quando usa o endpoint oficial padrão).
    /// </summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>
    /// Chave de API (obrigatória apenas para perfis Cloud como Gemini e OpenAI/GPT).
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Tempo máximo de espera pela inferência em segundos.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>
    /// Temperatura de amostragem (0.0 garante maior determinismo para respostas JSON estruturadas).
    /// </summary>
    public float Temperature { get; set; } = 0.0f;

    /// <summary>
    /// Parâmetros de otimização exclusivos para modelos locais em GPU com VRAM limitada (ex.: 6 GB VRAM).
    /// </summary>
    public LocalGpuTuning LocalTuning { get; set; } = new();
}

/// <summary>
/// Parâmetros dedicados à execução eficiente em GPUs locais de entrada/intermediárias (ex.: 6 GB VRAM).
/// Impede que o KV-Cache padrão (64K+ tokens) transborde para a CPU e cause lentidão extrema.
/// </summary>
public class LocalGpuTuning
{
    /// <summary>
    /// Tamanho máximo da janela de contexto em tokens. 4096 mantém modelos 7B–8B Q4 100% dentro de 6 GB de VRAM.
    /// </summary>
    public int NumCtx { get; set; } = 4096;

    /// <summary>
    /// Limite opcional de tokens gerados na resposta (null = ilimitado pelo driver).
    /// </summary>
    public int? NumPredict { get; set; }

    /// <summary>
    /// Tempo que o modelo permanece carregado na VRAM entre chamadas (ex.: "5m", "0" para descarregar imediatamente).
    /// </summary>
    public string KeepAlive { get; set; } = "5m";

    /// <summary>
    /// Quando verdadeiro, solicita ao Ollama que desative cadeias extensas de pensamento interno (think: false).
    /// </summary>
    public bool DisableThinking { get; set; } = true;

    /// <summary>
    /// Quando verdadeiro, remove blocos residuais &lt;think&gt;...&lt;/think&gt; da resposta antes da desserialização JSON.
    /// </summary>
    public bool StripThinkTags { get; set; } = true;
}

#region Classes Legadas (Mantidas para Retrocompatibilidade)

public class GeminiSettings
{
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gemini-1.5-flash";
    public int TimeoutSeconds { get; set; } = 30;
}

public class OllamaLocalSettings
{
    public string Uri { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "phi3:mini";
    public int TimeoutSeconds { get; set; } = 30;
}

public class DeepSeekLocalSettings
{
    public string Uri { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "deepseek-r1:8b";
    public int TimeoutSeconds { get; set; } = 90;
    public string KeepAlive { get; set; } = "5m";
}

#endregion Classes Legadas
