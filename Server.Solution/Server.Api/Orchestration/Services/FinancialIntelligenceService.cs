using Core.Ai.Agent.Models;
using Core.Ai.Agent.Services.Interfaces;
using Financial.Analyzer.Contracts.Constants;
using Financial.Analyzer.Contracts.Models;
using Microsoft.Extensions.Logging;
using Server.Api.Infrastructure.Interface;
using Server.Api.Models;
using Server.Api.Orchestration.Interface;

namespace Server.Api.Services
{
    /// <summary>
    /// Executa a inteligência financeira em duas camadas:
    /// 1) Determinística (regras da planilha expenses.xlsx com normalização sem acentos e prioridade por especificidade);
    /// 2) Probabilística (IA via Core.Ai.Agent apenas para itens pendentes).
    /// Também detecta duplicidades, consolida o Dashboard e sugere novas regras para expenses.xlsx.
    /// </summary>
    public class FinancialIntelligenceService : IFinancialIntelligenceService
    {
        private const string FinancialAnalystSystemPrompt = """
            Atue como um analista financeiro sênior. Você receberá uma lista numerada de descrições de transações bancárias.
            Analise cada item e retorne estritamente um array JSON com a mesma quantidade e ordem dos itens enviados, contendo objetos com:
            - "SuggestedCategory": string contendo a categoria sugerida em maiúsculas (Ex: MERCADO, FARMACIA, ALUGUEL, LAZER, TRANSPORTE, ASSINATURAS, RESTAURANTE).
            - "ConfidenceLevel": valor numérico decimal entre 0.0 e 1.0 representando o nível de certeza.
            - "Reasoning": string explicativa curta (máximo 120 caracteres) do porquê da categoria.
            Não adicione textos explicativos ou blocos de Markdown fora do array JSON.
            """;

        private readonly IAiCoreAgentService _aiAgentService;
        private readonly IDataSanitizerService _sanitizer;
        private readonly ILogger<FinancialIntelligenceService> _logger;

        public FinancialIntelligenceService(
            IAiCoreAgentService aiAgentService,
            IDataSanitizerService sanitizer,
            ILogger<FinancialIntelligenceService> logger)
        {
            _aiAgentService = aiAgentService ?? throw new ArgumentNullException(nameof(aiAgentService));
            _sanitizer = sanitizer ?? throw new ArgumentNullException(nameof(sanitizer));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public StatementResponse AnalyzeSpending(List<SpendingData> extractedTransactions, List<Expense> expenses)
        {
            var statementResponse = new StatementResponse();

            // Pré-normaliza e ordena as regras por tamanho decrescente de Origin para que
            // regras mais específicas (ex.: "UBER EATS") tenham precedência sobre genéricas ("UBER").
            var normalizedRules = expenses
                .Where(e => !string.IsNullOrWhiteSpace(e.Origin))
                .Select(e => (Rule: e, NormalizedOrigin: _sanitizer.NormalizeForComparison(e.Origin)))
                .Where(x => !string.IsNullOrEmpty(x.NormalizedOrigin))
                .OrderByDescending(x => x.NormalizedOrigin.Length)
                .ToList();

            foreach (var item in extractedTransactions)
            {
                if (string.IsNullOrWhiteSpace(item.Subject))
                    continue;

                string subjectNormalized = _sanitizer.NormalizeForComparison(item.Subject);

                // 1. O sinal original define se a transação representa entrada (Crédito) ou saída (Débito)
                item.IsCredit = item.Value > 0;

                // 2. Busca correspondência normalizada (sem acento/caixa) na planilha de regras
                var matched = normalizedRules.FirstOrDefault(r =>
                    subjectNormalized.Contains(r.NormalizedOrigin, StringComparison.Ordinal));

                if (matched.Rule != null)
                {
                    item.Category = matched.Rule.Group;
                    item.CategoryOwner = matched.Rule.SubGroup;
                    item.SourceRule = FinancialDomainConstants.SourceRuleLocal;
                }
                else
                {
                    item.Category = FinancialDomainConstants.PendingCategory;
                    item.SourceRule = FinancialDomainConstants.SourceRulePending;
                }

                // 3. Score de impacto financeiro baseado no valor absoluto
                item.Score = CalculateFinancialImpactScore(item.Value);

                // 4. Padroniza débitos com sinal negativo para soma líquida consistente no Dashboard
                item.Value = item.IsCredit ? Math.Abs(item.Value) : -Math.Abs(item.Value);
            }

            statementResponse.SpendingDataList = extractedTransactions;
            return statementResponse;
        }

        public int MarkPossibleDuplicates(List<SpendingData> spendingList)
        {
            if (spendingList == null || spendingList.Count <= 1)
                return 0;

            // Agrupa por chave financeira (Data + Banco + Descrição Normalizada + Valor)
            // para sinalizar sobreposição quando o usuário sobe múltiplos CSVs.
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            int duplicatesCount = 0;

            foreach (var item in spendingList)
            {
                string key = $"{item.Date}|{item.Bank}|{_sanitizer.NormalizeForComparison(item.Subject)}|{item.Value:F2}";

                if (!seenKeys.Add(key))
                {
                    item.IsPossibleDuplicate = true;
                    duplicatesCount++;
                }
            }

            if (duplicatesCount > 0)
            {
                _logger.LogWarning("Detectadas {Count} possíveis transações duplicadas na importação.", duplicatesCount);
            }

            return duplicatesCount;
        }

        public async Task<(List<SpendingData> Items, string? FallbackReason)> AnalyzeSpendingUsingIAAsync(
            List<SpendingData> spendingList,
            CancellationToken cancellationToken = default)
        {
            var pendingItems = spendingList
                .Where(s =>
                    (s.Category == FinancialDomainConstants.PendingCategory || string.IsNullOrWhiteSpace(s.Category)) &&
                    !_sanitizer.NormalizeForComparison(s.Category).Equals(FinancialDomainConstants.InternalTransferCategory, StringComparison.Ordinal))
                .ToList();

            if (pendingItems.Count == 0)
            {
                _logger.LogInformation("Nenhum item pendente para classificação via IA. Todas as transações foram cobertas por regras locais.");
                return (spendingList, null);
            }

            // Agrupa por descrição normalizada para enviar cada estabelecimento/descrição apenas 1 vez à IA,
            // reduzindo drasticamente o volume de tokens e o tempo de inferência.
            var groupedPending = pendingItems
                .GroupBy(item => _sanitizer.NormalizeForComparison(item.Subject))
                .ToList();

            var representativeItems = groupedPending.Select(g => g.First()).ToList();

            _logger.LogInformation(
                "Enviando {UniqueCount} descrições únicas (de {PendingCount} transações pendentes) para classificação por IA.",
                representativeItems.Count,
                pendingItems.Count);

            AiAgentResponse<AiTransactionResult> aiResponse = await _aiAgentService.ProcessBatchAsync<SpendingData, AiTransactionResult>(
                inputs: representativeItems,
                systemPrompt: FinancialAnalystSystemPrompt,
                textExtractor: x => x.Subject ?? "Transação desconhecida",
                cancellationToken: cancellationToken);

            if (!aiResponse.IsSuccess)
            {
                string reason = aiResponse.IsUnavailable
                    ? aiResponse.ErrorMessage
                    : aiResponse.IsTimeout
                        ? $"Tempo limite excedido pelo provedor de IA: {aiResponse.ErrorMessage}"
                        : aiResponse.ErrorMessage;

                _logger.LogWarning(
                    "Fallback de IA acionado (Motivo: {ReasonType}). Detalhe: {Message}",
                    aiResponse.FailureReason,
                    aiResponse.ErrorMessage);

                return (spendingList, reason);
            }

            var aiResults = aiResponse.Data.ToList();

            // Replica o resultado da IA de cada descrição única para todas as transações correspondentes
            for (int i = 0; i < groupedPending.Count && i < aiResults.Count; i++)
            {
                var result = aiResults[i];
                string resolvedCategory = string.IsNullOrWhiteSpace(result.SuggestedCategory)
                    ? FinancialDomainConstants.PendingCategory
                    : result.SuggestedCategory.Trim().ToUpperInvariant();

                foreach (var item in groupedPending[i])
                {
                    item.Category = resolvedCategory;
                    item.ConfidenceLevel = result.ConfidenceLevel;
                    item.IAExplanation = result.Reasoning;
                    item.ProcessedByIA = true;
                    item.SourceRule = FinancialDomainConstants.SourceRuleAi;
                }
            }

            return (spendingList, null);
        }

        public void GenerateDashboardTotals(StatementResponse processedData)
        {
            processedData.Dashboard = processedData.SpendingDataList
                .GroupBy(x => string.IsNullOrWhiteSpace(x.Category)
                    ? FinancialDomainConstants.UncategorizedLabel
                    : x.Category.Trim().ToUpperInvariant())
                .Select(g => new FinancialDashboard
                {
                    Category = g.Key,
                    Total = g.Sum(x => x.Value),
                    TransactionCount = g.Count()
                })
                .OrderBy(d => d.Total) // Maiores gastos (mais negativos) primeiro; créditos ao final
                .ToList();
        }

        public List<SuggestedExpenseRule> ExtractSuggestedRules(List<SpendingData> reviewedItems, List<Expense> existingExpenses)
        {
            var existingNormalizedOrigins = existingExpenses
                .Where(e => !string.IsNullOrWhiteSpace(e.Origin))
                .Select(e => _sanitizer.NormalizeForComparison(e.Origin))
                .Where(o => !string.IsNullOrEmpty(o))
                .ToList();

            // Considera apenas itens que receberam uma categoria válida (diferente de "???" / vazio)
            // e cuja descrição ainda não é coberta por nenhuma regra vigente de expenses.xlsx.
            return reviewedItems
                .Where(item =>
                    !string.IsNullOrWhiteSpace(item.Subject) &&
                    !string.IsNullOrWhiteSpace(item.Category) &&
                    item.Category.Trim() != FinancialDomainConstants.PendingCategory)
                .Where(item =>
                {
                    string subjectNorm = _sanitizer.NormalizeForComparison(item.Subject);
                    return !existingNormalizedOrigins.Any(origin => subjectNorm.Contains(origin, StringComparison.Ordinal));
                })
                .GroupBy(item => _sanitizer.NormalizeForComparison(item.Subject))
                .Select(group =>
                {
                    var representative = group.First();
                    return new SuggestedExpenseRule
                    {
                        Origin = representative.Subject!.Trim(),
                        Group = representative.Category!.Trim().ToUpperInvariant(),
                        SubGroup = representative.CategoryOwner?.Trim() ?? string.Empty,
                        Occurrences = group.Count()
                    };
                })
                .OrderByDescending(r => r.Occurrences)
                .ThenBy(r => r.Origin, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static string CalculateFinancialImpactScore(decimal value)
        {
            decimal absoluteValue = Math.Abs(value);

            if (absoluteValue <= FinancialDomainConstants.LowScoreMaxValue)
                return FinancialDomainConstants.ScoreLow;

            if (absoluteValue <= FinancialDomainConstants.MediumScoreMaxValue)
                return FinancialDomainConstants.ScoreMedium;

            return FinancialDomainConstants.ScoreHigh;
        }
    }
}
