using Financial.Analyzer.Contracts.Constants;
using Financial.Analyzer.Contracts.Enums;
using Financial.Analyzer.Contracts.Models;
using Microsoft.Extensions.Logging;
using Server.Api.Models;
using Server.Api.Orchestration.Interface;
using Server.Api.Services.Interfaces;
using System.Globalization;

namespace Server.Api.Orchestration
{
    /// <summary>
    /// Coordena ponta a ponta as duas etapas do fluxo operacional:
    /// - Etapa 1: CSVs bancários -> Regras locais -> Detecção de duplicatas -> IA com fallback -> Dashboard -> Pré-Planilha.
    /// - Etapa 2: Pré-Planilha revisada -> Recálculo de Dashboard -> Sugestão de novas regras -> Planilha Final.
    /// </summary>
    public class FinancialOrchestrator : IFinancialOrchestrator
    {
        private static readonly CultureInfo PtBrCulture = new("pt-BR");

        private readonly IFinancialIntelligenceService _financialIntelligenceService;
        private readonly IStatementService _statementService;
        private readonly IExpenseService _expenseService;
        private readonly IStatementXlsService _statementXlsService;
        private readonly ILogger<FinancialOrchestrator> _logger;

        public FinancialOrchestrator(
            IFinancialIntelligenceService financialIntelligenceService,
            IStatementService statementService,
            IExpenseService expenseService,
            IStatementXlsService statementXlsService,
            ILogger<FinancialOrchestrator> logger)
        {
            _financialIntelligenceService = financialIntelligenceService;
            _statementService = statementService;
            _expenseService = expenseService;
            _statementXlsService = statementXlsService;
            _logger = logger;
        }

        public async Task<StatementResponse> ExecuteOrchestrationAsync(
            IReadOnlyList<UploadedFileContent> files,
            bool useAi = false,
            CancellationToken cancellationToken = default)
        {
            // 01. Processa arquivos CSV com o motor extensível e coleta auditoria por arquivo
            var (transactions, audit) = await _statementService.ProcessCsvFilesAsync(files, cancellationToken);

            if (transactions.Count == 0)
            {
                _logger.LogWarning("Nenhuma transação válida foi extraída dos {FileCount} arquivo(s) enviado(s).", files.Count);
                return new StatementResponse { ImportAudit = audit };
            }

            // 02. Mapeia transações brutas e carrega catálogo de despesas conhecidas (expenses.xlsx)
            List<SpendingData> allSpending = MapToSpendingData(transactions);
            List<Expense> expenses = await _expenseService.GetAllAsync(cancellationToken);

            // 03. Aplica a Inteligência Local (determinística via expenses.xlsx)
            StatementResponse statementResponse = _financialIntelligenceService.AnalyzeSpending(allSpending, expenses);

            // 04. Detecta possíveis transações duplicadas entre múltiplos CSVs
            audit.TotalPossibleDuplicates = _financialIntelligenceService.MarkPossibleDuplicates(statementResponse.SpendingDataList);
            statementResponse.ImportAudit = audit;

            // 05. Executa a Inteligência Artificial SOMENTE quando o usuário habilitar explicitamente o switch (useAi = true)
            if (useAi)
            {
                var (classifiedItems, fallbackReason) = await _financialIntelligenceService
                    .AnalyzeSpendingUsingIAAsync(statementResponse.SpendingDataList, cancellationToken);

                statementResponse.SpendingDataList = classifiedItems;

                if (!string.IsNullOrWhiteSpace(fallbackReason))
                {
                    ApplyIAFallback(statementResponse.SpendingDataList, fallbackReason);
                    statementResponse.AiFallbackReason = fallbackReason;
                }
            }
            else
            {
                _logger.LogInformation("Análise por IA desabilitada pelo usuário (useAi=false). Processamento mantido apenas com regras locais.");
            }

            // 06. Consolida totais por categoria para o Dashboard
            _financialIntelligenceService.GenerateDashboardTotals(statementResponse);

            // 07. Gera a Pré-Planilha Excel (.xlsx) diretamente em memória (Base64)
            await _statementXlsService.CreatePreFormatedExcelAsync(statementResponse, cancellationToken);

            return statementResponse;
        }

        public async Task<StatementResponse> ExecuteFinalExcelOrchestrationAsync(
            UploadedFileContent reviewedExcelFile,
            CancellationToken cancellationToken = default)
        {
            // 01. Lê os lançamentos revisados pelo usuário na pré-planilha
            List<SpendingData> reviewedItems = await _statementXlsService.ReadReviewedPreFormExcelAsync(reviewedExcelFile, cancellationToken);

            var statementResponse = new StatementResponse
            {
                SpendingDataList = reviewedItems
            };

            if (reviewedItems.Count == 0)
            {
                _logger.LogWarning("A pré-planilha '{FileName}' não contém lançamentos válidos.", reviewedExcelFile.FileName);
                return statementResponse;
            }

            // 02. Recalcula o Dashboard com as categorias ajustadas manualmente
            _financialIntelligenceService.GenerateDashboardTotals(statementResponse);

            // 03. Identifica novas regras sugeridas para retroalimentar expenses.xlsx sem banco de dados
            List<Expense> existingExpenses = await _expenseService.GetAllAsync(cancellationToken);
            statementResponse.SuggestedRules = _financialIntelligenceService.ExtractSuggestedRules(reviewedItems, existingExpenses);

            // 04. Gera a Planilha Final agrupada + aba "Novas Regras Sugeridas" em memória
            await _statementXlsService.CreateFinalExcelAsync(statementResponse, cancellationToken);

            return statementResponse;
        }

        #region Helpers

        private static List<SpendingData> MapToSpendingData(List<TransactionModel> transactions)
        {
            return transactions.Select(raw => new SpendingData
            {
                Date = raw.Date.ToString(FinancialDomainConstants.DefaultDateFormat, PtBrCulture),
                Subject = raw.Description,
                Value = raw.Value,
                IsCredit = raw.Value > 0,
                FinancialType = FinancialType.Ignore,
                Bank = raw.OriginBank,
                Score = null
            }).ToList();
        }

        private static void ApplyIAFallback(List<SpendingData> list, string reason)
        {
            foreach (var item in list)
            {
                bool isPending = item.Category == FinancialDomainConstants.PendingCategory || string.IsNullOrWhiteSpace(item.Category);
                if (!item.ProcessedByIA && isPending)
                {
                    item.SourceRule = $"Fallback: {reason}";
                    item.IAExplanation = $"A categorização automática não foi concluída: {reason}";
                    item.ConfidenceLevel = 0;
                }
            }
        }

        #endregion Helpers
    }
}
