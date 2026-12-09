using Core.Ai.Agent.Models;
using Core.Ai.Agent.Services.Interfaces;
using Financial.Analyzer.Contracts.Constants;
using Financial.Analyzer.Contracts.Models;
using Microsoft.Extensions.Logging.Abstractions;
using OfficeOpenXml;
using OfficeOpenXml.Style;
using OfficeOpenXml.Table;
using Server.Api.Constants;
using Server.Api.Infrastructure;
using Server.Api.Models;
using Server.Api.Orchestration;
using Server.Api.Orchestration.Contracts;
using Server.Api.Parsers;
using Server.Api.Services;
using Server.Api.Services.Interfaces;
using System.Text;
using Xunit;

namespace Financial.Analyzer.Tests;

public class FinancialWorkflowTests
{
    static FinancialWorkflowTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        ExcelPackage.License.SetNonCommercialPersonal("Tests");
    }

    [Fact]
    public void AnalyzeSpending_ShouldNormalizeAccents_PreferMoreSpecificRule_AndDetectDuplicates()
    {
        var sanitizer = new DataSanitizerService();
        var intelligence = new FinancialIntelligenceService(
            new FakeTimeoutAiService(),
            sanitizer,
            NullLogger<FinancialIntelligenceService>.Instance);

        var rules = new List<Expense>
        {
            new() { Origin = "UBER", Group = "TRANSPORTE", SubGroup = "App" },
            new() { Origin = "UBER EATS", Group = "RESTAURANTE", SubGroup = "Delivery" },
            new() { Origin = "FARMACIA", Group = "SAUDE", SubGroup = "Remedios" }
        };

        var items = new List<SpendingData>
        {
            new() { Date = "05/06/2026", Bank = "Nubank", Subject = "Uber Eats Pedido 123", Value = -55m },
            new() { Date = "05/06/2026", Bank = "Nubank", Subject = "Uber Eats Pedido 123", Value = -55m },
            new() { Date = "06/06/2026", Bank = "Nubank", Subject = "Farmácia São Paulo", Value = -120m }
        };

        var analyzed = intelligence.AnalyzeSpending(items, rules);
        int duplicates = intelligence.MarkPossibleDuplicates(analyzed.SpendingDataList);

        Assert.Equal("RESTAURANTE", analyzed.SpendingDataList[0].Category);
        Assert.Equal("SAUDE", analyzed.SpendingDataList[2].Category);
        Assert.Equal(1, duplicates);
        Assert.True(analyzed.SpendingDataList[1].IsPossibleDuplicate);
    }

    [Fact]
    public async Task FullHumanInTheLoopWorkflow_ShouldHandleAiFallback_RecalculateDashboard_AndSuggestNewRules()
    {
        var sanitizer = new DataSanitizerService();
        var parsers = new IBankParser[] { new BbBankParser(sanitizer), new NubankParser(sanitizer) };
        var parserFactory = new BankParserFactory(parsers);
        var statementService = new StatementService(parserFactory, NullLogger<StatementService>.Instance);
        var xlsService = new StatementXlsService(parserFactory);
        var intelligence = new FinancialIntelligenceService(
            new FakeTimeoutAiService(),
            sanitizer,
            NullLogger<FinancialIntelligenceService>.Instance);

        var expenseService = new InMemoryExpenseService(new List<Expense>
        {
            new() { Origin = "MERCADO CENTRAL", Group = "MERCADO", SubGroup = "Casa" }
        });

        var orchestrator = new FinancialOrchestrator(
            intelligence,
            statementService,
            expenseService,
            xlsService,
            NullLogger<FinancialOrchestrator>.Instance);

        // Etapa 1: Upload CSV no formato real da fatura Nubank (compras positivas com vírgula decimal entre aspas)
        string nubankCsv = string.Join("\n", new[]
        {
            "date,title,amount",
            "2026-06-10,Mercado Central,\"200,00\"",
            "2026-05-20,Assinatura StreamXYZ,\"49,90\""
        });

        using var csvFile = new UploadedFileContent("nubank.csv", new MemoryStream(Encoding.UTF8.GetBytes(nubankCsv)));
        var step1Result = await orchestrator.ExecuteOrchestrationAsync(new[] { csvFile }, useAi: true);

        Assert.Equal(2, step1Result.SpendingDataList.Count);
        Assert.False(string.IsNullOrWhiteSpace(step1Result.FileBase64));
        Assert.False(string.IsNullOrWhiteSpace(step1Result.AiFallbackReason));
        Assert.Contains("Tempo limite excedido", step1Result.AiFallbackReason);

        // Simula interferência humana na Pré-Planilha: categoriza "Assinatura StreamXYZ" como "ASSINATURAS"
        byte[] preFormBytes = Convert.FromBase64String(step1Result.FileBase64);
        byte[] editedPreFormBytes;
        using (var ms = new MemoryStream(preFormBytes))
        using (var package = new ExcelPackage(ms))
        {
            var sheet = package.Workbook.Worksheets[ExcelLayoutConstants.PreFormSheetName];
            for (int r = 2; r <= sheet.Dimension.Rows; r++)
            {
                if (sheet.Cells[r, ExcelLayoutConstants.PreFormColumns.Subject].Text.Contains("StreamXYZ"))
                {
                    sheet.Cells[r, ExcelLayoutConstants.PreFormColumns.Category].Value = "ASSINATURAS";
                    sheet.Cells[r, ExcelLayoutConstants.PreFormColumns.CategoryOwner].Value = "Lazer";
                }
            }
            editedPreFormBytes = await package.GetAsByteArrayAsync();
        }

        // Etapa 2: Reenvio da Pré-Planilha revisada -> Planilha Final + Dashboard recalculado + Sugestão de regra
        using var editedFile = new UploadedFileContent("preForm-revisado.xlsx", new MemoryStream(editedPreFormBytes));
        var step2Result = await orchestrator.ExecuteFinalExcelOrchestrationAsync(editedFile);

        Assert.Equal(2, step2Result.Dashboard.Count);
        Assert.Contains(step2Result.Dashboard, d => d.Category == "ASSINATURAS" && d.Total == -49.90m);
        Assert.Contains(step2Result.Dashboard, d => d.Category == "MERCADO" && d.Total == -200.00m);

        // Nova regra sugerida para "Assinatura StreamXYZ" (não estava em expenses.xlsx)
        Assert.Single(step2Result.SuggestedRules);
        Assert.Equal("Assinatura StreamXYZ", step2Result.SuggestedRules[0].Origin);
        Assert.Equal("ASSINATURAS", step2Result.SuggestedRules[0].Group);

        // Confirma presença da aba "Novas Regras Sugeridas" na Planilha Final
        using var finalStream = new MemoryStream(Convert.FromBase64String(step2Result.FileBase64));
        using var finalPkg = new ExcelPackage(finalStream);
        Assert.NotNull(finalPkg.Workbook.Worksheets[ExcelLayoutConstants.FinalSheetName]);
        Assert.NotNull(finalPkg.Workbook.Worksheets[ExcelLayoutConstants.SuggestedRulesSheetName]);
    }

    [Fact]
    public async Task CreateFinalExcelAsync_ShouldOrderSummaryBlocksAndOpenGroupsExactlyAsSpecified()
    {
        var sanitizer = new DataSanitizerService();
        var parserFactory = new BankParserFactory(new IBankParser[] { new BbBankParser(sanitizer), new NubankParser(sanitizer) });
        var xlsService = new StatementXlsService(parserFactory);

        var response = new StatementResponse
        {
            SpendingDataList = new List<SpendingData>
            {
                new() { Date = "10/11/2026", Bank = "BB", Subject = "Compra Ricardo", Category = "RICARDO", Value = -100m, IsCredit = false },
                new() { Date = "05/11/2026", Bank = "BB", Subject = "Conta Luz", Category = "CASA", Value = -250m, IsCredit = false },
                new() { Date = "08/11/2026", Bank = "Nubank", Subject = "Drogaria", Category = "FARMÁCIA", Value = -120m, IsCredit = false },
                // Mesmo com IsCredit=true residual (ex.: pré-planilha antiga do Nubank), MERCADO não deve entrar em CRÉDITOS
                new() { Date = "09/11/2026", Bank = "Nubank", Subject = "Tauste", Category = "MERCADO", Value = -300m, IsCredit = true },
                new() { Date = "02/11/2026", Bank = "Nubank", Subject = "Pão", Category = "PADARIA", Value = -40m, IsCredit = false },
                new() { Date = "04/11/2026", Bank = "Nubank", Subject = "Frutas", Category = "QUITANDA", Value = -35m, IsCredit = false },
                new() { Date = "07/11/2026", Bank = "Nubank", Subject = "Compra Diva", Category = "DIVA", Value = -80m, IsCredit = false },
                new() { Date = "16/11/2026", Bank = "BB", Subject = "Recebimento Aluguel", Category = "ALUGUEL", Value = 7373m, IsCredit = true },
                new() { Date = "03/11/2026", Bank = "BB", Subject = "INSS", Category = "CRÉDITO", Value = 1621m, IsCredit = true },
                new() { Date = "06/11/2026", Bank = "BB", Subject = "ATM", Category = "SAQUE", Value = -200m, IsCredit = false },
                new() { Date = "09/11/2026", Bank = "BB", Subject = "Fundo DI", Category = "RESGATE", Value = 400m, IsCredit = true }
            }
        };

        await xlsService.CreateFinalExcelAsync(response);

        using var ms = new MemoryStream(Convert.FromBase64String(response.FileBase64));
        using var pkg = new ExcelPackage(ms);
        var sheet = pkg.Workbook.Worksheets[ExcelLayoutConstants.FinalSheetName];

        // Bloco 1 (Topo): CRÉDITOS, SAQUES E RESGATES (linhas 1..4)
        Assert.Equal("CRÉDITOS, SAQUES E RESGATES", sheet.Cells[1, ExcelLayoutConstants.FinalColumns.Subject].Text);
        Assert.Equal("CRÉDITOS", sheet.Cells[2, ExcelLayoutConstants.FinalColumns.Subject].Text);
        // CRÉDITOS soma INSS (1621) + ALUGUEL (7373) = 8994 (sem misturar RESGATE)
        Assert.Equal(8994.0, Convert.ToDouble(sheet.Cells[2, ExcelLayoutConstants.FinalColumns.Value].Value));
        Assert.Equal(2, Convert.ToInt32(sheet.Cells[2, ExcelLayoutConstants.FinalColumns.CategoryOwner].Value));
        Assert.Equal("SAQUES", sheet.Cells[3, ExcelLayoutConstants.FinalColumns.Subject].Text);
        Assert.Equal(200.0, Convert.ToDouble(sheet.Cells[3, ExcelLayoutConstants.FinalColumns.Value].Value));
        Assert.Equal("RESGATES", sheet.Cells[4, ExcelLayoutConstants.FinalColumns.Subject].Text);
        Assert.Equal(400.0, Convert.ToDouble(sheet.Cells[4, ExcelLayoutConstants.FinalColumns.Value].Value));

        // Bloco 2: RESUMO POR GRUPOS (linha 6 cabeçalho, linhas 7..15 grupos + TOTAL GERAL)
        Assert.Equal("RESUMO POR GRUPOS", sheet.Cells[6, ExcelLayoutConstants.FinalColumns.Subject].Text);
        string[] expectedSummary = { "CASA", "FARMACIA", "MERCADO", "PADARIA", "QUITANDA", "DIVA", "RICARDO", "ALUGUEL", "TOTAL GERAL" };
        for (int i = 0; i < expectedSummary.Length; i++)
        {
            Assert.Equal(expectedSummary[i], sheet.Cells[7 + i, ExcelLayoutConstants.FinalColumns.Subject].Text);
        }

        // TOTAL GERAL = 250+120+300+40+35+80+100+7373 = 8298
        Assert.Equal(8298.0, Convert.ToDouble(sheet.Cells[15, ExcelLayoutConstants.FinalColumns.Value].Value));

        // Bloco 3: Grupos abertos começando em CASA na ordem prioritária exata (linha 17 após 1 linha em branco)
        Assert.Equal("CASA", sheet.Cells[17, ExcelLayoutConstants.FinalColumns.Subject].Text);
        Assert.Equal("FARMACIA", sheet.Cells[21, ExcelLayoutConstants.FinalColumns.Subject].Text);
        Assert.Equal("MERCADO", sheet.Cells[25, ExcelLayoutConstants.FinalColumns.Subject].Text);

        // Valida Recolhimento (Outline) nos grupos abertos: cabeçalho/subtotal em nível 0, lançamentos em nível 1
        Assert.False(sheet.OutLineSummaryBelow);
        Assert.Equal(0, sheet.Row(17).OutlineLevel); // Cabeçalho CASA
        Assert.Equal(1, sheet.Row(18).OutlineLevel); // Lançamento CASA
        Assert.Equal(0, sheet.Row(19).OutlineLevel); // SUBTOTAL DO GRUPO CASA

        // Valida Tabelas Excel independentes por grupo com filtro/ordenação habilitados e paleta preservada
        Assert.Equal(11, sheet.Tables.Count);
        var casaTable = sheet.Tables["Tbl_CASA"];
        Assert.NotNull(casaTable);
        Assert.True(casaTable.ShowFilter);
        Assert.Equal(TableStyles.None, casaTable.TableStyle);
        Assert.Equal("DATA", sheet.Cells[21, ExcelLayoutConstants.FinalColumns.Date].Text);
        Assert.Equal("VALOR", sheet.Cells[21, ExcelLayoutConstants.FinalColumns.Value].Text);
        // No .xlsx reaberto, datas reais do Excel são gravadas como serial numérico (OA Date) + formato dd/MM/yyyy
        Assert.IsType<double>(sheet.Cells[18, ExcelLayoutConstants.FinalColumns.Date].Value);
        Assert.Equal(ExcelLayoutConstants.DateDisplayFormat, sheet.Cells[18, ExcelLayoutConstants.FinalColumns.Date].Style.Numberformat.Format);
        Assert.Equal(new DateTime(2026, 11, 5), sheet.Cells[18, ExcelLayoutConstants.FinalColumns.Date].GetValue<DateTime>());

        // Valida nova aba consolidada "Todos os Lançamentos" com tabela única ordenável/filtrável
        var allSheet = pkg.Workbook.Worksheets[ExcelLayoutConstants.AllTransactionsSheetName];
        Assert.NotNull(allSheet);
        Assert.Equal(12, allSheet.Dimension.End.Row); // 1 cabeçalho + 11 lançamentos
        var allTable = allSheet.Tables[ExcelLayoutConstants.AllTransactionsTableName];
        Assert.NotNull(allTable);
        Assert.True(allTable.ShowFilter);
        Assert.Equal(TableStyles.None, allTable.TableStyle);
        Assert.IsType<double>(allSheet.Cells[2, ExcelLayoutConstants.FinalColumns.Date].Value);
        Assert.Equal(ExcelLayoutConstants.DateDisplayFormat, allSheet.Cells[2, ExcelLayoutConstants.FinalColumns.Date].Style.Numberformat.Format);

        // Valida formato sem "R$" na coluna de valor e regra de alinhamento (Valor à direita; demais colunas à esquerda)
        Assert.Equal(ExcelLayoutConstants.CurrencyNumberFormat, sheet.Cells[2, ExcelLayoutConstants.FinalColumns.Value].Style.Numberformat.Format);
        Assert.Equal(ExcelLayoutConstants.CurrencyNumberFormat, sheet.Cells[18, ExcelLayoutConstants.FinalColumns.Value].Style.Numberformat.Format);
        Assert.DoesNotContain("R$", sheet.Cells[18, ExcelLayoutConstants.FinalColumns.Value].Style.Numberformat.Format);

        Assert.Equal(ExcelHorizontalAlignment.Right, sheet.Cells[2, ExcelLayoutConstants.FinalColumns.Value].Style.HorizontalAlignment);
        Assert.Equal(ExcelHorizontalAlignment.Right, sheet.Cells[17, ExcelLayoutConstants.FinalColumns.Value].Style.HorizontalAlignment);
        Assert.Equal(ExcelHorizontalAlignment.Right, sheet.Cells[18, ExcelLayoutConstants.FinalColumns.Value].Style.HorizontalAlignment);
        Assert.Equal(ExcelHorizontalAlignment.Right, allSheet.Cells[2, ExcelLayoutConstants.FinalColumns.Value].Style.HorizontalAlignment);

        int[] leftAlignedColumns =
        {
            ExcelLayoutConstants.FinalColumns.Date,
            ExcelLayoutConstants.FinalColumns.Bank,
            ExcelLayoutConstants.FinalColumns.Subject,
            ExcelLayoutConstants.FinalColumns.Category,
            ExcelLayoutConstants.FinalColumns.CategoryOwner,
            ExcelLayoutConstants.FinalColumns.Score
        };

        foreach (int col in leftAlignedColumns)
        {
            Assert.Equal(ExcelHorizontalAlignment.Left, sheet.Cells[17, col].Style.HorizontalAlignment);
            Assert.Equal(ExcelHorizontalAlignment.Left, sheet.Cells[18, col].Style.HorizontalAlignment);
            Assert.Equal(ExcelHorizontalAlignment.Left, allSheet.Cells[2, col].Style.HorizontalAlignment);
        }

        Assert.Equal(ExcelHorizontalAlignment.Left, sheet.Cells[1, ExcelLayoutConstants.FinalColumns.CategoryOwner].Style.HorizontalAlignment);
        Assert.Equal(ExcelHorizontalAlignment.Left, sheet.Cells[2, ExcelLayoutConstants.FinalColumns.CategoryOwner].Style.HorizontalAlignment);

        // Valida larguras compactas e determinísticas (independentes de fontes do SO no Docker Linux)
        Assert.InRange(sheet.Column(ExcelLayoutConstants.FinalColumns.Date).Width, 9.0, 13.0);
        Assert.InRange(sheet.Column(ExcelLayoutConstants.FinalColumns.Bank).Width, 8.0, 12.0);
        Assert.InRange(sheet.Column(ExcelLayoutConstants.FinalColumns.Value).Width, 9.0, 15.0);
        Assert.InRange(sheet.Column(ExcelLayoutConstants.FinalColumns.Score).Width, 8.0, 12.0);
    }

    [Fact]
    public async Task CreateFinalExcelAsync_ShouldUsePredominantMonthForFileName_IgnoringIsolatedPreviousMonthDate()
    {
        var sanitizer = new DataSanitizerService();
        var parserFactory = new BankParserFactory(new IBankParser[] { new BbBankParser(sanitizer), new NubankParser(sanitizer) });
        var xlsService = new StatementXlsService(parserFactory);

        var response = new StatementResponse
        {
            SpendingDataList = new List<SpendingData>
            {
                new() { Date = "30/10/2026", Bank = "BB", Subject = "Compra isolada fim de outubro", Category = "CASA", Value = -50m },
                new() { Date = "03/11/2026", Bank = "BB", Subject = "Compra 1 Novembro", Category = "CASA", Value = -100m },
                new() { Date = "10/11/2026", Bank = "Nubank", Subject = "Compra 2 Novembro", Category = "MERCADO", Value = -200m },
                new() { Date = "25/11/2026", Bank = "Nubank", Subject = "Compra 3 Novembro", Category = "FARMACIA", Value = -80m }
            }
        };

        await xlsService.CreateFinalExcelAsync(response);

        Assert.Equal("final-Extrato-11-NOVEMBRO-2026.xlsx", response.FileName);
    }

    [Fact]
    public async Task ExecuteOrchestrationAsync_ShouldSkipAiCompletely_WhenUseAiIsFalse()
    {
        var sanitizer = new DataSanitizerService();
        var parsers = new IBankParser[] { new NubankParser(sanitizer) };
        var parserFactory = new BankParserFactory(parsers);
        var statementService = new StatementService(parserFactory, NullLogger<StatementService>.Instance);
        var xlsService = new StatementXlsService(parserFactory);
        var spyAiService = new FakeTimeoutAiService();
        var intelligence = new FinancialIntelligenceService(
            spyAiService,
            sanitizer,
            NullLogger<FinancialIntelligenceService>.Instance);

        var expenseService = new InMemoryExpenseService(new List<Expense>());
        var orchestrator = new FinancialOrchestrator(
            intelligence,
            statementService,
            expenseService,
            xlsService,
            NullLogger<FinancialOrchestrator>.Instance);

        string nubankCsv = "date,title,amount\n2026-06-10,Loja Desconhecida,\"45,00\"";
        using var csvFile = new UploadedFileContent("nubank.csv", new MemoryStream(Encoding.UTF8.GetBytes(nubankCsv)));

        // Padrão (useAi = false): nunca deve acionar o serviço de IA
        var result = await orchestrator.ExecuteOrchestrationAsync(new[] { csvFile });

        Assert.Equal(0, spyAiService.CallCount);
        Assert.Null(result.AiFallbackReason);
        Assert.Single(result.SpendingDataList);
        Assert.Equal(FinancialDomainConstants.PendingCategory, result.SpendingDataList[0].Category);
        Assert.False(string.IsNullOrWhiteSpace(result.FileBase64));
    }

    private sealed class FakeTimeoutAiService : IAiCoreAgentService
    {
        public int CallCount { get; private set; }

        public Task<AiAgentResponse<TOut>> ProcessBatchAsync<TIn, TOut>(
            IEnumerable<TIn> inputs,
            string systemPrompt,
            Func<TIn, string> textExtractor,
            CancellationToken cancellationToken = default,
            string? profileName = null) where TOut : class
        {
            CallCount++;
            return Task.FromResult(new AiAgentResponse<TOut>
            {
                IsSuccess = false,
                FailureReason = AiFailureReason.Timeout,
                ErrorMessage = "Timeout simulado de 30s"
            });
        }
    }

    private sealed class InMemoryExpenseService : IExpenseService
    {
        private readonly List<Expense> _expenses;
        public InMemoryExpenseService(List<Expense> expenses) => _expenses = expenses;
        public Task<List<Expense>> GetAllAsync(CancellationToken cancellationToken = default) => Task.FromResult(_expenses);
        public Task SaveFileAsync(UploadedFileContent file, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<byte[]?> GetRawFileAsync(CancellationToken cancellationToken = default) => Task.FromResult<byte[]?>(null);
    }
}
