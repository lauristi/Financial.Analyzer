using Financial.Analyzer.Contracts.Constants;
using Financial.Analyzer.Contracts.Enums;
using Financial.Analyzer.Contracts.Models;
using OfficeOpenXml;
using OfficeOpenXml.Style;
using OfficeOpenXml.Table;
using Server.Api.Constants;
using Server.Api.Models;
using Server.Api.Orchestration.Interface;
using Server.Api.Parsers;
using System.Drawing;
using System.Globalization;
using System.Text;

namespace Server.Api.Orchestration.Contracts
{
    /// <summary>
    /// Gera e lê as planilhas Excel (.xlsx) 100% em memória (stateless) utilizando EPPlus.
    /// Aplica paleta pastel suave (<see cref="ExcelThemeConstants"/>) e organiza a Planilha Final em:
    /// 1) Aba "Resumo de Gastos": Bloco de Créditos/Saques/Resgates, Resumo por Grupos + Total Geral
    ///    e Grupos Abertos com recolhimento nativo (+ / -) e tabelas independentes ordenáveis;
    /// 2) Aba "Todos os Lançamentos": tabela única consolidada para filtragem e ordenação global do mês;
    /// 3) Aba "Novas Regras Sugeridas": sugestões prontas para copiar/colar em expenses.xlsx.
    /// </summary>
    public class StatementXlsService : IStatementXlsService
    {
        private static readonly CultureInfo PtBrCulture = new("pt-BR");

        private readonly BankParserFactory _bankParserFactory;

        public StatementXlsService(BankParserFactory bankParserFactory)
        {
            _bankParserFactory = bankParserFactory ?? throw new ArgumentNullException(nameof(bankParserFactory));
        }

        #region Etapa 1 - Geração da Pré-Planilha

        public async Task<StatementResponse> CreatePreFormatedExcelAsync(
            StatementResponse statementResponse,
            CancellationToken cancellationToken = default)
        {
            string fileName = CreateXlsArchiveName(ExcelLayoutConstants.PreFormFilePrefix, statementResponse.SpendingDataList);
            statementResponse.FileName = fileName;
            statementResponse.FilePath = fileName;

            using var package = new ExcelPackage();
            var worksheet = package.Workbook.Worksheets.Add(ExcelLayoutConstants.PreFormSheetName);
            ApplyBaseWorksheetStyle(worksheet);

            // 1. Cabeçalhos segmentados por cor pastel (Financeiro | IA | Controle)
            var headers = ExcelLayoutConstants.PreFormColumns.VisibleHeaders;
            worksheet.Row(1).Height = ExcelThemeConstants.HeaderRowHeight;

            for (int col = 1; col <= headers.Length; col++)
            {
                var cell = worksheet.Cells[1, col];
                cell.Value = headers[col - 1];
                cell.Style.Font.Name = ExcelThemeConstants.FontFamily;
                cell.Style.Font.Size = ExcelThemeConstants.HeaderFontSize;
                cell.Style.Font.Bold = true;
                cell.Style.HorizontalAlignment = col == ExcelLayoutConstants.PreFormColumns.Value
                    ? ExcelHorizontalAlignment.Right
                    : ExcelHorizontalAlignment.Left;
                cell.Style.VerticalAlignment = ExcelVerticalAlignment.Center;

                var (bgColor, textColor) = ResolvePreFormHeaderPalette(col);
                ApplySolidFill(cell, bgColor);
                cell.Style.Font.Color.SetColor(textColor);

                cell.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
                cell.Style.Border.Bottom.Color.SetColor(ExcelThemeConstants.BorderHeader);
                cell.Style.Border.Right.Style = ExcelBorderStyle.Hair;
                cell.Style.Border.Right.Color.SetColor(ExcelThemeConstants.BorderSoft);
            }

            // 2. Preenchimento das linhas (pendências primeiro, depois categoria e ordem cronológica)
            int currentRow = 2;
            var orderedItems = statementResponse.SpendingDataList
                .OrderByDescending(x => x.Category == FinancialDomainConstants.PendingCategory)
                .ThenBy(x => x.Category)
                .ThenBy(x => ParseTransactionDateOrMin(x.Date));

            foreach (var item in orderedItems)
            {
                worksheet.Row(currentRow).Height = ExcelThemeConstants.DataRowHeight;

                worksheet.Cells[currentRow, ExcelLayoutConstants.PreFormColumns.Date].Value = item.Date;
                worksheet.Cells[currentRow, ExcelLayoutConstants.PreFormColumns.Bank].Value = item.Bank;
                worksheet.Cells[currentRow, ExcelLayoutConstants.PreFormColumns.Subject].Value = item.Subject;
                worksheet.Cells[currentRow, ExcelLayoutConstants.PreFormColumns.Category].Value = item.Category;
                worksheet.Cells[currentRow, ExcelLayoutConstants.PreFormColumns.CategoryOwner].Value = item.CategoryOwner;
                worksheet.Cells[currentRow, ExcelLayoutConstants.PreFormColumns.Value].Value = Math.Abs(item.Value);
                worksheet.Cells[currentRow, ExcelLayoutConstants.PreFormColumns.Score].Value = item.Score;
                worksheet.Cells[currentRow, ExcelLayoutConstants.PreFormColumns.SourceRule].Value = item.SourceRule;

                var confCell = worksheet.Cells[currentRow, ExcelLayoutConstants.PreFormColumns.ConfidenceLevel];
                if (item.ConfidenceLevel.HasValue)
                {
                    confCell.Value = item.ConfidenceLevel.Value;
                    confCell.Style.Numberformat.Format = ExcelLayoutConstants.PercentNumberFormat;
                }

                worksheet.Cells[currentRow, ExcelLayoutConstants.PreFormColumns.IaExplanation].Value = item.IAExplanation;
                worksheet.Cells[currentRow, ExcelLayoutConstants.PreFormColumns.IsCredit].Value = item.IsCredit;
                worksheet.Cells[currentRow, ExcelLayoutConstants.PreFormColumns.FinancialType].Value = (int)item.FinancialType;
                worksheet.Cells[currentRow, ExcelLayoutConstants.PreFormColumns.IsPossibleDuplicate].Value = item.IsPossibleDuplicate ? "SIM" : string.Empty;

                ApplyPreFormRowStyle(worksheet, currentRow, headers.Length, item);
                currentRow++;
            }

            // 3. Formatação global, AutoFilter e ajuste das colunas ao tamanho mínimo do conteúdo
            int lastRow = currentRow - 1;
            if (lastRow >= 2)
            {
                var valueRange = worksheet.Cells[2, ExcelLayoutConstants.PreFormColumns.Value, lastRow, ExcelLayoutConstants.PreFormColumns.Value];
                valueRange.Style.Numberformat.Format = ExcelThemeConstants.CurrencyFormat;

                worksheet.Cells[1, 1, lastRow, headers.Length].AutoFilter = true;
                AutoFitMinimumWidth(worksheet);
            }

            worksheet.View.FreezePanes(2, 1);

            byte[] excelBytes = await package.GetAsByteArrayAsync(cancellationToken);
            statementResponse.FileBase64 = Convert.ToBase64String(excelBytes);

            return statementResponse;
        }

        #endregion Etapa 1 - Geração da Pré-Planilha

        #region Etapa 2 - Leitura da Pré-Planilha Revisada e Geração da Planilha Final

        public async Task<List<SpendingData>> ReadReviewedPreFormExcelAsync(
            UploadedFileContent file,
            CancellationToken cancellationToken = default)
        {
            var items = new List<SpendingData>();

            using var stream = new MemoryStream();
            if (file.Content.CanSeek)
                file.Content.Position = 0;

            await file.Content.CopyToAsync(stream, cancellationToken);
            stream.Position = 0;

            using var package = new ExcelPackage(stream);
            var worksheet = package.Workbook.Worksheets.FirstOrDefault();
            if (worksheet == null)
                return items;

            int rowCount = worksheet.Dimension?.Rows ?? 0;

            for (int row = 2; row <= rowCount; row++)
            {
                object? dateVal = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Date].Value;
                object? amountVal = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Value].Value;

                if (dateVal == null || amountVal == null)
                    continue;

                // Ignora linhas de cabeçalho duplicadas acidentalmente durante a revisão manual no Excel
                string rawDateText = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Date].Text?.Trim() ?? string.Empty;
                string rawCategoryText = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Category].Text?.Trim() ?? string.Empty;
                if (rawDateText.Equals("Data", StringComparison.OrdinalIgnoreCase) ||
                    rawCategoryText.Equals("Categoria", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                DateTime parsedDate = ParseExcelDateCell(dateVal, rawDateText);
                decimal parsedAmount = ParseExcelDecimalCell(amountVal, worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Value].Text);

                if (parsedDate == DateTime.MinValue && parsedAmount == 0m)
                    continue;

                object? isCreditCell = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.IsCredit].Value;
                bool isCredit = ParseExcelBoolCell(isCreditCell, defaultValue: false);

                decimal signedValue = isCredit ? Math.Abs(parsedAmount) : -Math.Abs(parsedAmount);

                object? confVal = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.ConfidenceLevel].Value;
                object? finTypeVal = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.FinancialType].Value;

                string duplicateFlag = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.IsPossibleDuplicate].Text?.Trim() ?? string.Empty;

                items.Add(new SpendingData
                {
                    Date = parsedDate != DateTime.MinValue
                        ? parsedDate.ToString(FinancialDomainConstants.DefaultDateFormat, PtBrCulture)
                        : worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Date].Text,
                    Bank = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Bank].Text,
                    Subject = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Subject].Text,
                    Category = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Category].Text,
                    CategoryOwner = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.CategoryOwner].Text,
                    Value = signedValue,
                    Score = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Score].Text,
                    SourceRule = string.IsNullOrWhiteSpace(worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.SourceRule].Text)
                        ? FinancialDomainConstants.SourceRuleManual
                        : worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.SourceRule].Text,
                    ConfidenceLevel = confVal != null && double.TryParse(confVal.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double conf)
                        ? conf
                        : null,
                    IAExplanation = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.IaExplanation].Text,
                    IsCredit = isCredit,
                    FinancialType = finTypeVal != null && int.TryParse(finTypeVal.ToString(), out int finTypeInt)
                        ? (FinancialType)finTypeInt
                        : FinancialType.Ignore,
                    IsPossibleDuplicate = duplicateFlag.Equals("SIM", StringComparison.OrdinalIgnoreCase)
                });
            }

            return items;
        }

        public async Task<StatementResponse> CreateFinalExcelAsync(
            StatementResponse statementResponse,
            CancellationToken cancellationToken = default)
        {
            string fileName = CreateXlsArchiveName(ExcelLayoutConstants.FinalFilePrefix, statementResponse.SpendingDataList);
            statementResponse.FileName = fileName;
            statementResponse.FilePath = fileName;

            using var outputPackage = new ExcelPackage();
            ExcelWorksheet outSheet = outputPackage.Workbook.Worksheets.Add(ExcelLayoutConstants.FinalSheetName);
            ApplyBaseWorksheetStyle(outSheet);

            // Coloca o botão de recolhimento (- / +) na linha do cabeçalho de cada grupo (acima das transações).
            // Assim, ao recolher um grupo (ou clicar no nível [1] no canto superior esquerdo do Excel),
            // o cabeçalho do grupo e seu SUBTOTAL DO GRUPO permanecem visíveis.
            outSheet.OutLineSummaryBelow = false;

            // Nomes de Tabelas Excel (ListObject) precisam ser únicos em toda a pasta de trabalho.
            var usedTableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Agrupa todos os lançamentos pela chave canônica da categoria (normalizada sem acento/plural especial)
            var groupsByCanonicalKey = statementResponse.SpendingDataList
                .GroupBy(x => NormalizeCategoryCanonicalKey(x.Category))
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderBy(x => ParseTransactionDateOrMin(x.Date)).ToList(),
                    StringComparer.Ordinal);

            // Monta a lista de despesas do Bloco 1: 7 grupos fixos na ordem obrigatória + eventuais outras despesas
            var fixedExpenses = ExcelLayoutConstants.PrimaryExpenseGroupOrder.ToList();
            var movementSet = ExcelLayoutConstants.FinancialMovementGroupOrder.ToHashSet(StringComparer.Ordinal);
            var fixedExpenseSet = fixedExpenses.ToHashSet(StringComparer.Ordinal);
            string internalTransferKey = NormalizeCategoryCanonicalKey(FinancialDomainConstants.InternalTransferCategory);

            var extraExpenseKeys = groupsByCanonicalKey.Keys
                .Where(k => !fixedExpenseSet.Contains(k) && !movementSet.Contains(k) && k != internalTransferKey)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();

            var expenseSummaryOrder = fixedExpenses.Concat(extraExpenseKeys).ToList();
            var movementSummaryOrder = ExcelLayoutConstants.FinancialMovementGroupOrder.ToList();

            // Guarda a linha de resumo de cada categoria para vincular fórmulas aos subtotais dos grupos abertos
            var summaryRowByKey = new Dictionary<string, int>(StringComparer.Ordinal);
            int creditsSummaryRow = 0;

            int currentRow = 1;

            // =========================================================================
            // BLOCO 1: CRÉDITOS, SAQUES E RESGATES (no topo da planilha)
            // CRÉDITOS agrega exclusivamente as categorias de receita definidas em
            // ExcelLayoutConstants.CreditSummaryGroupKeys (CREDITO + ALUGUEL).
            // =========================================================================
            var creditGroupKeys = ExcelLayoutConstants.CreditSummaryGroupKeys.ToHashSet(StringComparer.Ordinal);

            CreateSummarySectionHeader(
                outSheet,
                currentRow,
                sectionTitle: "CRÉDITOS, SAQUES E RESGATES",
                bgColor: ExcelThemeConstants.HeaderRulesBg,
                textColor: ExcelThemeConstants.HeaderRulesText);
            currentRow++;

            int totalCreditTransactions = creditGroupKeys.Sum(k =>
                groupsByCanonicalKey.TryGetValue(k, out var list) ? list.Count : 0);

            for (int i = 0; i < movementSummaryOrder.Count; i++)
            {
                string key = movementSummaryOrder[i];
                bool isCreditLine = key == "CREDITO";
                int itemCount = isCreditLine
                    ? totalCreditTransactions
                    : (groupsByCanonicalKey.TryGetValue(key, out var list) ? list.Count : 0);

                summaryRowByKey[key] = currentRow;
                if (isCreditLine)
                    creditsSummaryRow = currentRow;

                // CRÉDITOS em verde; SAQUES e RESGATES em vermelho para indicar natureza de retirada/consumo
                Color? valueColorOverride = itemCount == 0
                    ? null
                    : isCreditLine
                        ? ExcelThemeConstants.CreditText
                        : ExcelThemeConstants.DebitText;

                WriteSummaryRow(
                    outSheet,
                    currentRow,
                    FormatMovementDisplayLabel(key),
                    itemCount,
                    isAlternateRow: i % 2 == 1,
                    valueColorOverride: valueColorOverride);

                currentRow++;
            }

            currentRow += 1; // Espaço visual entre Bloco 1 e Bloco 2

            // =========================================================================
            // BLOCO 2: RESUMO POR GRUPOS (Ordem fixa + eventuais extras + TOTAL GERAL)
            // =========================================================================
            CreateSummarySectionHeader(
                outSheet,
                currentRow,
                sectionTitle: "RESUMO POR GRUPOS",
                bgColor: ExcelThemeConstants.HeaderFinanceBg,
                textColor: ExcelThemeConstants.HeaderFinanceText);
            currentRow++;

            int expenseSummaryStartRow = currentRow;
            for (int i = 0; i < expenseSummaryOrder.Count; i++)
            {
                string key = expenseSummaryOrder[i];
                var groupList = groupsByCanonicalKey.TryGetValue(key, out var list) ? list : null;
                int itemCount = groupList?.Count ?? 0;

                // Destaca em verde grupos de receita (ex.: ALUGUEL)
                bool isCreditCategory = itemCount > 0 && creditGroupKeys.Contains(key);

                summaryRowByKey[key] = currentRow;
                WriteSummaryRow(
                    outSheet,
                    currentRow,
                    key,
                    itemCount,
                    isAlternateRow: i % 2 == 1,
                    valueColorOverride: isCreditCategory ? ExcelThemeConstants.CreditText : null);

                currentRow++;
            }

            int expenseSummaryEndRow = currentRow - 1;
            WriteGrandTotalRow(outSheet, currentRow, "TOTAL GERAL", expenseSummaryStartRow, expenseSummaryEndRow);
            currentRow += 2; // Espaço visual antes dos Grupos Abertos

            // =========================================================================
            // BLOCO 3: GRUPOS ABERTOS (Detalhamento na ordem prioritária exata)
            // Ordem: 7 grupos fixos -> demais grupos -> CRÉDITOS/SAQUES/RESGATES -> MOVIMENTACAO INTERNA
            // =========================================================================
            var openGroupsOrder = expenseSummaryOrder
                .Concat(movementSummaryOrder)
                .Concat(groupsByCanonicalKey.ContainsKey(internalTransferKey) ? new[] { internalTransferKey } : Array.Empty<string>())
                .Where(k => groupsByCanonicalKey.ContainsKey(k) && groupsByCanonicalKey[k].Count > 0)
                .ToList();

            var subtotalRowByKey = new Dictionary<string, int>(StringComparer.Ordinal);
            var creditFormulaRefs = new List<string>();
            string valueColLetter = ExcelCellAddress.GetColumnLetter(ExcelLayoutConstants.FinalColumns.Value);

            foreach (string key in openGroupsOrder)
            {
                var groupItems = groupsByCanonicalKey[key];
                string displayTitle = FormatMovementDisplayLabel(key);

                // Cabeçalho de cada grupo (OutlineLevel = 0) com títulos completos em todas as colunas
                // para habilitar ordenação/filtro independente por meio de Tabela Excel nativa.
                int headerRow = currentRow;
                CreateFinalGroupHeader(outSheet, headerRow, displayTitle);
                currentRow++;

                int startRow = currentRow;
                int indexInGroup = 0;

                foreach (var item in groupItems)
                {
                    WriteFinalTransactionRow(outSheet, currentRow, item, isAlternateRow: indexInGroup % 2 == 1);

                    // OutlineLevel = 1 torna apenas os lançamentos recolhíveis, mantendo cabeçalho e subtotal visíveis.
                    outSheet.Row(currentRow).OutlineLevel = 1;

                    currentRow++;
                    indexInGroup++;
                }

                int endRow = currentRow - 1;

                // Converte o bloco [headerRow..endRow] em Tabela Excel independente.
                // Isso permite ordenar A-Z / Z-A ou filtrar somente os itens deste grupo sem afetar outros grupos.
                AttachSortableTable(
                    outSheet,
                    headerRow,
                    endRow,
                    ExcelLayoutConstants.FinalColumns.Score,
                    tablePrefix: ExcelLayoutConstants.GroupTableNamePrefix,
                    rawName: key,
                    usedTableNames);

                // Linha de SUBTOTAL DO GRUPO fica fora da Tabela (OutlineLevel = 0) para permanecer visível ao recolher.
                CreateFinalGroupSummary(outSheet, startRow, currentRow);
                subtotalRowByKey[key] = currentRow;

                // Soma no totalizador CRÉDITOS apenas os subtotais das categorias de receita (CREDITO + ALUGUEL)
                if (creditGroupKeys.Contains(key))
                {
                    creditFormulaRefs.Add($"{valueColLetter}{currentRow}");
                }

                currentRow += 2;
            }

            // Vincula as células de valor dos Blocos 1 e 2 via fórmula direta aos subtotais dos Grupos Abertos
            foreach (var (key, summaryRow) in summaryRowByKey)
            {
                if (summaryRow == creditsSummaryRow)
                    continue;

                var cell = outSheet.Cells[summaryRow, ExcelLayoutConstants.FinalColumns.Value];
                if (subtotalRowByKey.TryGetValue(key, out int subtotalRow))
                {
                    cell.Formula = $"={valueColLetter}{subtotalRow}";
                }
                else
                {
                    cell.Value = 0m;
                }
            }

            // Fórmula consolidada da linha CRÉDITOS (ex.: =F62+F85 somando ALUGUEL + CREDITO + quaisquer outros créditos)
            if (creditsSummaryRow > 0)
            {
                var creditsCell = outSheet.Cells[creditsSummaryRow, ExcelLayoutConstants.FinalColumns.Value];
                if (creditFormulaRefs.Count > 0)
                {
                    creditsCell.Formula = $"={string.Join("+", creditFormulaRefs)}";
                }
                else
                {
                    creditsCell.Value = 0m;
                }
            }

            // Aba adicional 1: Todos os Lançamentos (tabela única global para pesquisa, filtro e ordenação do mês inteiro)
            if (statementResponse.SpendingDataList.Count > 0)
            {
                AppendAllTransactionsSheet(outputPackage, statementResponse.SpendingDataList, usedTableNames);
            }

            // Aba adicional 2: Novas Regras Sugeridas (pronta para copiar/colar em expenses.xlsx)
            if (statementResponse.SuggestedRules.Count > 0)
            {
                AppendSuggestedRulesSheet(outputPackage, statementResponse.SuggestedRules);
            }

            // Calcula todas as fórmulas ANTES do AutoFit para que o EPPlus meça a largura real dos valores calculados
            outputPackage.Workbook.Calculate();
            AutoFitMinimumWidth(outSheet);

            byte[] bin = await outputPackage.GetAsByteArrayAsync(cancellationToken);
            statementResponse.FileBase64 = Convert.ToBase64String(bin);

            return statementResponse;
        }

        #endregion Etapa 2 - Leitura da Pré-Planilha Revisada e Geração da Planilha Final

        #region Helpers Visuais (Paleta Pastel)

        private static void ApplyBaseWorksheetStyle(ExcelWorksheet worksheet)
        {
            worksheet.Cells.Style.Font.Name = ExcelThemeConstants.FontFamily;
            worksheet.Cells.Style.Font.Size = ExcelThemeConstants.BaseFontSize;
            worksheet.Cells.Style.Font.Color.SetColor(ExcelThemeConstants.TextPrimary);
            worksheet.Cells.Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
            worksheet.View.ShowGridLines = true;
        }

        private static void CreateSummarySectionHeader(
            ExcelWorksheet outSheet,
            int row,
            string sectionTitle,
            Color bgColor,
            Color textColor)
        {
            outSheet.Row(row).Height = ExcelThemeConstants.HeaderRowHeight;

            var fullRow = outSheet.Cells[row, 1, row, ExcelLayoutConstants.FinalColumns.Score];
            ApplySolidFill(fullRow, bgColor);
            fullRow.Style.Font.Bold = true;
            fullRow.Style.Font.Color.SetColor(textColor);
            fullRow.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
            fullRow.Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
            fullRow.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
            fullRow.Style.Border.Bottom.Color.SetColor(ExcelThemeConstants.BorderHeader);

            outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Subject].Value = sectionTitle;
            outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.CategoryOwner].Value = "LANÇAMENTOS";

            outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Value].Value = "TOTAL";
            outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Value].Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
        }

        private static void WriteSummaryRow(
            ExcelWorksheet outSheet,
            int row,
            string label,
            int itemCount,
            bool isAlternateRow,
            Color? valueColorOverride = null)
        {
            outSheet.Row(row).Height = ExcelThemeConstants.DataRowHeight;

            var range = outSheet.Cells[row, 1, row, ExcelLayoutConstants.FinalColumns.Score];
            range.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
            range.Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
            range.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
            range.Style.Border.Bottom.Color.SetColor(ExcelThemeConstants.BorderSoft);

            if (isAlternateRow)
            {
                ApplySolidFill(range, ExcelThemeConstants.ZebraRowBg);
            }

            var labelCell = outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Subject];
            labelCell.Value = label;
            labelCell.Style.Font.Bold = true;
            labelCell.Style.Font.Color.SetColor(itemCount > 0 ? ExcelThemeConstants.TextPrimary : ExcelThemeConstants.TextMuted);

            var countCell = outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.CategoryOwner];
            countCell.Value = itemCount;
            countCell.Style.Font.Color.SetColor(ExcelThemeConstants.TextSecondary);

            var valueCell = outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Value];
            valueCell.Style.Numberformat.Format = ExcelThemeConstants.CurrencyFormat;
            valueCell.Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
            valueCell.Style.Font.Bold = true;
            valueCell.Style.Font.Color.SetColor(
                itemCount == 0
                    ? ExcelThemeConstants.TextMuted
                    : valueColorOverride ?? ExcelThemeConstants.TextPrimary);
        }

        private static void WriteGrandTotalRow(ExcelWorksheet outSheet, int row, string label, int startRow, int endRow)
        {
            outSheet.Row(row).Height = ExcelThemeConstants.GroupHeaderRowHeight;

            var range = outSheet.Cells[row, 1, row, ExcelLayoutConstants.FinalColumns.Score];
            ApplySolidFill(range, ExcelThemeConstants.FinalSummaryBg);
            range.Style.Font.Bold = true;
            range.Style.Font.Color.SetColor(ExcelThemeConstants.FinalSummaryText);
            range.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
            range.Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
            range.Style.Border.Top.Style = ExcelBorderStyle.Thin;
            range.Style.Border.Top.Color.SetColor(ExcelThemeConstants.BorderHeader);
            range.Style.Border.Bottom.Style = ExcelBorderStyle.Medium;
            range.Style.Border.Bottom.Color.SetColor(ExcelThemeConstants.BorderHeader);

            outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Subject].Value = label;

            var countRange = outSheet.Cells[startRow, ExcelLayoutConstants.FinalColumns.CategoryOwner, endRow, ExcelLayoutConstants.FinalColumns.CategoryOwner].Address;
            var totalCountCell = outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.CategoryOwner];
            totalCountCell.Formula = $"SUM({countRange})";

            var sumRange = outSheet.Cells[startRow, ExcelLayoutConstants.FinalColumns.Value, endRow, ExcelLayoutConstants.FinalColumns.Value].Address;
            var totalValueCell = outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Value];
            totalValueCell.Formula = $"ROUND(SUM({sumRange}),2)";
            totalValueCell.Style.Numberformat.Format = ExcelThemeConstants.CurrencyFormat;
            totalValueCell.Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
            totalValueCell.Style.Font.Color.SetColor(ExcelThemeConstants.HeaderFinanceText);
        }

        private static (Color Bg, Color Text) ResolvePreFormHeaderPalette(int col)
        {
            if (col <= ExcelLayoutConstants.PreFormColumns.Score)
                return (ExcelThemeConstants.HeaderFinanceBg, ExcelThemeConstants.HeaderFinanceText);

            if (col <= ExcelLayoutConstants.PreFormColumns.IaExplanation)
                return (ExcelThemeConstants.HeaderAiBg, ExcelThemeConstants.HeaderAiText);

            return (ExcelThemeConstants.HeaderMetaBg, ExcelThemeConstants.HeaderMetaText);
        }

        private static void ApplyPreFormRowStyle(ExcelWorksheet worksheet, int row, int totalColumns, SpendingData item)
        {
            var rowRange = worksheet.Cells[row, 1, row, totalColumns];
            rowRange.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
            rowRange.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
            rowRange.Style.Border.Bottom.Color.SetColor(ExcelThemeConstants.BorderSoft);

            if (item.IsPossibleDuplicate)
            {
                ApplySolidFill(rowRange, ExcelThemeConstants.DuplicateRowBg);
            }
            else if (row % 2 == 1)
            {
                ApplySolidFill(rowRange, ExcelThemeConstants.ZebraRowBg);
            }

            rowRange.Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
            worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Value].Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;

            var categoryCell = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Category];
            if (string.IsNullOrWhiteSpace(item.Category) || item.Category == FinancialDomainConstants.PendingCategory)
            {
                ApplySolidFill(categoryCell, ExcelThemeConstants.PendingBg);
                categoryCell.Style.Font.Color.SetColor(ExcelThemeConstants.PendingText);
                categoryCell.Style.Font.Bold = true;
            }

            var valueCell = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Value];
            valueCell.Style.Font.Bold = true;
            if (item.IsCredit)
            {
                if (!item.IsPossibleDuplicate)
                    ApplySolidFill(valueCell, ExcelThemeConstants.CreditBg);
                valueCell.Style.Font.Color.SetColor(ExcelThemeConstants.CreditText);
            }
            else
            {
                valueCell.Style.Font.Color.SetColor(ExcelThemeConstants.DebitText);
            }

            ApplyScorePillStyle(worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Score], item.Score);

            var aiBlock = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.SourceRule, row, ExcelLayoutConstants.PreFormColumns.IaExplanation];
            if (item.ProcessedByIA)
            {
                if (!item.IsPossibleDuplicate)
                    ApplySolidFill(aiBlock, ExcelThemeConstants.AiCellBg);

                worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.SourceRule].Style.Font.Color.SetColor(ExcelThemeConstants.AiCellText);

                var confCell = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.ConfidenceLevel];
                confCell.Style.Font.Bold = true;
                confCell.Style.Font.Color.SetColor(
                    item.ConfidenceLevel.HasValue && item.ConfidenceLevel.Value < FinancialDomainConstants.LowAiConfidenceThreshold
                        ? ExcelThemeConstants.AiLowConfText
                        : ExcelThemeConstants.AiCellText);

                worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.IaExplanation].Style.Font.Color.SetColor(ExcelThemeConstants.TextSecondary);
            }
            else
            {
                aiBlock.Style.Font.Color.SetColor(ExcelThemeConstants.TextSecondary);
            }

            var creditCell = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.IsCredit];
            if (item.IsCredit)
            {
                if (!item.IsPossibleDuplicate)
                    ApplySolidFill(creditCell, ExcelThemeConstants.CreditBg);
                creditCell.Style.Font.Color.SetColor(ExcelThemeConstants.CreditText);
                creditCell.Style.Font.Bold = true;
            }
            else
            {
                creditCell.Style.Font.Color.SetColor(ExcelThemeConstants.TextMuted);
            }

            worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.FinancialType].Style.Font.Color.SetColor(ExcelThemeConstants.TextMuted);

            if (item.IsPossibleDuplicate)
            {
                var dupCell = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.IsPossibleDuplicate];
                ApplySolidFill(dupCell, ExcelThemeConstants.DuplicateBadgeBg);
                dupCell.Style.Font.Color.SetColor(ExcelThemeConstants.DuplicateText);
                dupCell.Style.Font.Bold = true;
            }
        }

        private static void ApplyFinalDataRowStyle(ExcelWorksheet outSheet, int row, SpendingData item, bool isAlternateRow)
        {
            var rowRange = outSheet.Cells[row, 1, row, ExcelLayoutConstants.FinalColumns.Score];
            rowRange.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
            rowRange.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
            rowRange.Style.Border.Bottom.Color.SetColor(ExcelThemeConstants.BorderSoft);

            if (isAlternateRow)
            {
                ApplySolidFill(rowRange, ExcelThemeConstants.ZebraRowBg);
            }

            rowRange.Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
            outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Value].Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;

            var valueCell = outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Value];
            valueCell.Style.Font.Color.SetColor(item.IsCredit ? ExcelThemeConstants.CreditText : ExcelThemeConstants.TextPrimary);

            ApplyScorePillStyle(outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Score], item.Score);
        }

        private static void ApplyScorePillStyle(ExcelRange scoreCell, string? score)
        {
            scoreCell.Style.Font.Bold = true;

            switch (score?.ToUpperInvariant())
            {
                case FinancialDomainConstants.ScoreHigh:
                    ApplySolidFill(scoreCell, ExcelThemeConstants.ScoreHighBg);
                    scoreCell.Style.Font.Color.SetColor(ExcelThemeConstants.ScoreHighText);
                    break;
                case FinancialDomainConstants.ScoreMedium:
                    ApplySolidFill(scoreCell, ExcelThemeConstants.ScoreMediumBg);
                    scoreCell.Style.Font.Color.SetColor(ExcelThemeConstants.ScoreMediumText);
                    break;
                case FinancialDomainConstants.ScoreLow:
                    ApplySolidFill(scoreCell, ExcelThemeConstants.ScoreLowBg);
                    scoreCell.Style.Font.Color.SetColor(ExcelThemeConstants.ScoreLowText);
                    break;
            }
        }

        private static void AppendSuggestedRulesSheet(ExcelPackage package, List<SuggestedExpenseRule> suggestedRules)
        {
            var sheet = package.Workbook.Worksheets.Add(ExcelLayoutConstants.SuggestedRulesSheetName);
            ApplyBaseWorksheetStyle(sheet);

            string[] headers = { "Origem (Copiar para Coluna A)", "Grupo (Coluna B)", "SubGrupo (Coluna C)", "Ocorrências" };
            sheet.Row(1).Height = ExcelThemeConstants.HeaderRowHeight;

            for (int col = 1; col <= headers.Length; col++)
            {
                var cell = sheet.Cells[1, col];
                cell.Value = headers[col - 1];
                cell.Style.Font.Bold = true;
                cell.Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
                cell.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
                ApplySolidFill(cell, ExcelThemeConstants.HeaderRulesBg);
                cell.Style.Font.Color.SetColor(ExcelThemeConstants.HeaderRulesText);
                cell.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
                cell.Style.Border.Bottom.Color.SetColor(ExcelThemeConstants.BorderHeader);
            }

            int row = 2;
            foreach (var rule in suggestedRules)
            {
                sheet.Row(row).Height = ExcelThemeConstants.DataRowHeight;
                sheet.Cells[row, 1].Value = rule.Origin;
                sheet.Cells[row, 2].Value = rule.Group;
                sheet.Cells[row, 3].Value = rule.SubGroup;
                sheet.Cells[row, 4].Value = rule.Occurrences;

                var range = sheet.Cells[row, 1, row, 4];
                range.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
                range.Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
                range.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
                range.Style.Border.Bottom.Color.SetColor(ExcelThemeConstants.BorderSoft);

                if (row % 2 == 1)
                    ApplySolidFill(range, ExcelThemeConstants.ZebraRowBg);

                row++;
            }

            sheet.Cells[1, 1, row - 1, 4].AutoFilter = true;
            AutoFitMinimumWidth(sheet);
            sheet.View.FreezePanes(2, 1);
        }

        /// <summary>
        /// Escreve uma linha de lançamento no formato padronizado da Planilha Final.
        /// Reutilizado tanto nos Grupos Abertos ("Resumo de Gastos") quanto na aba "Todos os Lançamentos".
        /// </summary>
        private static void WriteFinalTransactionRow(
            ExcelWorksheet sheet,
            int row,
            SpendingData item,
            bool isAlternateRow)
        {
            sheet.Row(row).Height = ExcelThemeConstants.DataRowHeight;

            // Grava a data como DateTime real quando válida para que a ordenação da Tabela Excel seja cronológica
            // (se gravada como texto "dd/MM/yyyy", o Excel ordenaria alfabeticamente pelo dia).
            var dateCell = sheet.Cells[row, ExcelLayoutConstants.FinalColumns.Date];
            DateTime parsedDate = ParseTransactionDateOrMin(item.Date);
            if (parsedDate != DateTime.MinValue)
            {
                dateCell.Value = parsedDate;
                dateCell.Style.Numberformat.Format = ExcelLayoutConstants.DateDisplayFormat;
            }
            else
            {
                dateCell.Value = item.Date;
            }

            sheet.Cells[row, ExcelLayoutConstants.FinalColumns.Bank].Value = item.Bank;
            sheet.Cells[row, ExcelLayoutConstants.FinalColumns.Subject].Value = item.Subject;
            sheet.Cells[row, ExcelLayoutConstants.FinalColumns.Category].Value = item.Category;
            sheet.Cells[row, ExcelLayoutConstants.FinalColumns.CategoryOwner].Value = item.CategoryOwner;

            var valueCell = sheet.Cells[row, ExcelLayoutConstants.FinalColumns.Value];
            valueCell.Value = Math.Abs(item.Value);
            valueCell.Style.Numberformat.Format = ExcelThemeConstants.CurrencyFormat;

            sheet.Cells[row, ExcelLayoutConstants.FinalColumns.Score].Value = item.Score;

            ApplyFinalDataRowStyle(sheet, row, item, isAlternateRow);
        }

        /// <summary>
        /// Cria a aba auxiliar "Todos os Lançamentos" contendo todas as transações do mês em uma única Tabela Excel,
        /// permitindo filtrar por banco, dono ou ordenar alfabeticamente/por valor em visão consolidada.
        /// </summary>
        private static void AppendAllTransactionsSheet(
            ExcelPackage package,
            List<SpendingData> items,
            HashSet<string> usedTableNames)
        {
            var sheet = package.Workbook.Worksheets.Add(ExcelLayoutConstants.AllTransactionsSheetName);
            ApplyBaseWorksheetStyle(sheet);

            const int headerRow = 1;
            CreateFinalGroupHeader(
                sheet,
                headerRow,
                title: ExcelLayoutConstants.FinalColumns.SubjectHeader,
                bgColor: ExcelThemeConstants.HeaderFinanceBg,
                textColor: ExcelThemeConstants.HeaderFinanceText);

            var orderedItems = items
                .OrderBy(x => ParseTransactionDateOrMin(x.Date))
                .ThenBy(x => x.Subject, StringComparer.OrdinalIgnoreCase)
                .ToList();

            int currentRow = headerRow + 1;
            for (int i = 0; i < orderedItems.Count; i++)
            {
                WriteFinalTransactionRow(sheet, currentRow, orderedItems[i], isAlternateRow: i % 2 == 1);
                currentRow++;
            }

            int lastRow = currentRow - 1;
            AttachSortableTable(
                sheet,
                headerRow,
                lastRow,
                ExcelLayoutConstants.FinalColumns.Score,
                tablePrefix: string.Empty,
                rawName: ExcelLayoutConstants.AllTransactionsTableName,
                usedTableNames);

            AutoFitMinimumWidth(sheet);
            sheet.View.FreezePanes(2, 1);
        }

        /// <summary>
        /// Registra um intervalo [headerRow..endRow] como Tabela Excel nativa (ListObject) com filtro/ordenação ativos.
        /// Usa TableStyles.None para preservar integralmente a paleta pastel aplicada célula a célula.
        /// </summary>
        private static void AttachSortableTable(
            ExcelWorksheet sheet,
            int headerRow,
            int endRow,
            int lastColumn,
            string tablePrefix,
            string rawName,
            HashSet<string> usedTableNames)
        {
            if (endRow < headerRow)
                return;

            string tableName = BuildValidExcelTableName(tablePrefix, rawName, usedTableNames);
            var tableRange = sheet.Cells[headerRow, 1, endRow, lastColumn];
            var table = sheet.Tables.Add(tableRange, tableName);

            table.TableStyle = TableStyles.None;
            table.ShowHeader = true;
            table.ShowFilter = true;
            table.ShowTotal = false;
        }

        /// <summary>
        /// Gera um identificador de Tabela válido para o Excel (apenas letras, números e '_', iniciando por letra,
        /// sem espaços ou acentos e único em toda a pasta de trabalho).
        /// </summary>
        private static string BuildValidExcelTableName(string prefix, string rawName, HashSet<string> usedTableNames)
        {
            string normalized = NormalizeCategoryCanonicalKey(rawName);
            var sb = new StringBuilder(prefix.Length + normalized.Length + 4);
            sb.Append(prefix);

            foreach (char c in normalized)
            {
                if (char.IsAsciiLetterOrDigit(c) || c == '_')
                    sb.Append(c);
                else if (char.IsWhiteSpace(c) || c == '-')
                    sb.Append('_');
            }

            string baseName = sb.ToString().Trim('_');
            if (string.IsNullOrEmpty(baseName) || !char.IsAsciiLetter(baseName[0]))
            {
                baseName = $"{ExcelLayoutConstants.GroupTableNamePrefix}Grupo";
            }

            string candidate = baseName;
            int suffix = 2;
            while (!usedTableNames.Add(candidate))
            {
                candidate = $"{baseName}_{suffix++}";
            }

            return candidate;
        }

        /// <summary>
        /// Garante que o título da coluna de descrição (nome do grupo) não colida com os demais cabeçalhos fixos
        /// da Tabela Excel, evitando erro de coluna duplicada no arquivo .xlsx.
        /// </summary>
        private static string ResolveSafeSubjectColumnHeader(string title)
        {
            string trimmed = string.IsNullOrWhiteSpace(title)
                ? ExcelLayoutConstants.FinalColumns.SubjectHeader
                : title.Trim();

            bool collidesWithFixedHeader =
                trimmed.Equals(ExcelLayoutConstants.FinalColumns.DateHeader, StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals(ExcelLayoutConstants.FinalColumns.BankHeader, StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals(ExcelLayoutConstants.FinalColumns.CategoryHeader, StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals(ExcelLayoutConstants.FinalColumns.CategoryOwnerHeader, StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals(ExcelLayoutConstants.FinalColumns.ValueHeader, StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals(ExcelLayoutConstants.FinalColumns.ScoreHeader, StringComparison.OrdinalIgnoreCase);

            return collidesWithFixedHeader
                ? $"{ExcelLayoutConstants.FinalColumns.SubjectHeader} ({trimmed})"
                : trimmed;
        }

        private static void CreateFinalGroupHeader(
            ExcelWorksheet outSheet,
            int actualRow,
            string title,
            Color? bgColor = null,
            Color? textColor = null)
        {
            outSheet.Row(actualRow).Height = ExcelThemeConstants.GroupHeaderRowHeight;

            string subjectHeader = ResolveSafeSubjectColumnHeader(title);
            string[] headers =
            {
                ExcelLayoutConstants.FinalColumns.DateHeader,
                ExcelLayoutConstants.FinalColumns.BankHeader,
                subjectHeader,
                ExcelLayoutConstants.FinalColumns.CategoryHeader,
                ExcelLayoutConstants.FinalColumns.CategoryOwnerHeader,
                ExcelLayoutConstants.FinalColumns.ValueHeader,
                ExcelLayoutConstants.FinalColumns.ScoreHeader
            };

            Color fill = bgColor ?? ExcelThemeConstants.FinalGroupHeaderBg;
            Color fg = textColor ?? ExcelThemeConstants.FinalGroupHeaderText;

            for (int col = 0; col < headers.Length; col++)
            {
                var cell = outSheet.Cells[actualRow, col + 1];
                cell.Value = headers[col];
                cell.Style.Font.Bold = true;
                cell.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
                ApplySolidFill(cell, fill);
                cell.Style.Font.Color.SetColor(fg);
                cell.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
                cell.Style.Border.Bottom.Color.SetColor(ExcelThemeConstants.BorderHeader);

                cell.Style.HorizontalAlignment = (col + 1) == ExcelLayoutConstants.FinalColumns.Value
                    ? ExcelHorizontalAlignment.Right
                    : ExcelHorizontalAlignment.Left;
            }
        }

        private static void CreateFinalGroupSummary(ExcelWorksheet outSheet, int startRow, int currentRow)
        {
            outSheet.Row(currentRow).Height = ExcelThemeConstants.DataRowHeight;
            string[] summary = { "", "", "SUBTOTAL DO GRUPO", "", "", "", "" };

            for (int col = 0; col < summary.Length; col++)
            {
                var cell = outSheet.Cells[currentRow, col + 1];
                cell.Value = summary[col];
                cell.Style.Font.Bold = true;
                cell.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
                ApplySolidFill(cell, ExcelThemeConstants.FinalSummaryBg);
                cell.Style.Font.Color.SetColor(ExcelThemeConstants.FinalSummaryText);
                cell.Style.Border.Top.Style = ExcelBorderStyle.Thin;
                cell.Style.Border.Top.Color.SetColor(ExcelThemeConstants.BorderHeader);
                cell.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
                cell.Style.Border.Bottom.Color.SetColor(ExcelThemeConstants.BorderHeader);
                cell.Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
            }

            // ROUND(SUM(...), 2) elimina ruídos de ponto flutuante (ex.: 934.55000000000018) e mantém o total
            // intacto mesmo quando as linhas do grupo estão recolhidas pelo Outline.
            var sumRange = outSheet.Cells[startRow, ExcelLayoutConstants.FinalColumns.Value, currentRow - 1, ExcelLayoutConstants.FinalColumns.Value].Address;
            var totalCell = outSheet.Cells[currentRow, ExcelLayoutConstants.FinalColumns.Value];
            totalCell.Formula = $"ROUND(SUM({sumRange}),2)";
            totalCell.Style.Numberformat.Format = ExcelThemeConstants.CurrencyFormat;
            totalCell.Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
        }

        private static void ApplySolidFill(ExcelRange range, Color color)
        {
            range.Style.Fill.PatternType = ExcelFillStyle.Solid;
            range.Style.Fill.BackgroundColor.SetColor(color);
        }

        /// <summary>
        /// Ajusta todas as colunas ao tamanho mínimo real do conteúdo sem depender de fontes do SO.
        /// Motivo: em containers Docker Linux (mcr.microsoft.com/dotnet/aspnet:8.0), a fonte "Segoe UI"
        /// não está instalada e o AutoFitColumns() do EPPlus recorre a um fallback genérico que deixa
        /// todas as colunas exageradamente largas.
        /// Deve ser chamado após Workbook.Calculate() para medir os valores reais das fórmulas.
        /// </summary>
        private static void AutoFitMinimumWidth(ExcelWorksheet worksheet)
        {
            if (worksheet.Dimension == null)
                return;

            // Identifica linhas que possuem setas de filtro (Tabelas Excel ou AutoFilter) para reservar espaço da seta
            var filterHeaderRows = new HashSet<int>();
            foreach (var table in worksheet.Tables)
            {
                if (table.ShowFilter)
                    filterHeaderRows.Add(table.Address.Start.Row);
            }

            if (worksheet.AutoFilter?.Address != null)
            {
                filterHeaderRows.Add(worksheet.AutoFilter.Address.Start.Row);
            }

            int startRow = worksheet.Dimension.Start.Row;
            int endRow = worksheet.Dimension.End.Row;
            int startCol = worksheet.Dimension.Start.Column;
            int endCol = worksheet.Dimension.End.Column;

            for (int col = startCol; col <= endCol; col++)
            {
                double maxWidth = 0;

                for (int row = startRow; row <= endRow; row++)
                {
                    var cell = worksheet.Cells[row, col];
                    string displayText = ResolveCellDisplayText(cell);
                    if (string.IsNullOrEmpty(displayText))
                        continue;

                    double width = EstimateTextWidth(displayText, cell.Style.Font.Bold);

                    if (filterHeaderRows.Contains(row))
                        width += 2.8; // Espaço reservado para o botão dropdown do filtro

                    if (width > maxWidth)
                        maxWidth = width;
                }

                // Margem mínima de respiro (1.8) evita "###" em números sem desperdiçar largura
                worksheet.Column(col).Width = Math.Clamp(Math.Round(maxWidth + 1.8, 2), 6.0, 65.0);
            }
        }

        /// <summary>
        /// Obtém o texto efetivamente exibido na célula (inclusive datas formatadas e valores calculados de fórmulas)
        /// para estimar a largura mínima necessária de forma determinística entre Windows e Linux.
        /// </summary>
        private static string ResolveCellDisplayText(ExcelRange cell)
        {
            object? val = cell.Value;
            if (val == null)
                return string.Empty;

            string format = cell.Style.Numberformat.Format ?? string.Empty;

            if (val is DateTime dt)
                return dt.ToString(ExcelLayoutConstants.DateDisplayFormat, PtBrCulture);

            if (format.Equals(ExcelLayoutConstants.DateDisplayFormat, StringComparison.OrdinalIgnoreCase) && val is double oaDate)
                return DateTime.FromOADate(oaDate).ToString(ExcelLayoutConstants.DateDisplayFormat, PtBrCulture);

            if (format.Equals(ExcelThemeConstants.CurrencyFormat, StringComparison.OrdinalIgnoreCase))
            {
                if (val is decimal dec) return dec.ToString(ExcelLayoutConstants.CurrencyNumberFormat, PtBrCulture);
                if (val is double dbl) return dbl.ToString(ExcelLayoutConstants.CurrencyNumberFormat, PtBrCulture);
                if (val is int i) return i.ToString(ExcelLayoutConstants.CurrencyNumberFormat, PtBrCulture);
                if (val is long l) return l.ToString(ExcelLayoutConstants.CurrencyNumberFormat, PtBrCulture);
            }

            if (format.Equals(ExcelLayoutConstants.PercentNumberFormat, StringComparison.OrdinalIgnoreCase) && val is double pct)
                return pct.ToString(ExcelLayoutConstants.PercentNumberFormat, PtBrCulture);

            return cell.Text?.Trim() ?? val.ToString()?.Trim() ?? string.Empty;
        }

        /// <summary>
        /// Estima a largura de um texto em unidades de coluna do Excel para fonte proporcional (Segoe UI 10).
        /// Considera pesos distintos para maiúsculas, dígitos, minúsculas e caracteres estreitos.
        /// </summary>
        private static double EstimateTextWidth(string text, bool isBold)
        {
            double width = 0;

            foreach (char c in text)
            {
                width += c switch
                {
                    ' ' or '.' or ',' or ':' or ';' or '/' or '-' or 'i' or 'l' or 'I' or 'j' or 't' or '1' => 0.55,
                    >= '0' and <= '9' => 0.95,
                    _ when char.IsUpper(c) => 1.05,
                    _ => 0.88
                };
            }

            return isBold ? width * 1.08 : width;
        }

        #endregion Helpers Visuais (Paleta Pastel)

        #region Helpers de Normalização, Data e Conversão

        /// <summary>
        /// Normaliza o nome da categoria (sem acentos, maiúsculas e singular canônico para CREDITO/SAQUE/RESGATE)
        /// garantindo agrupamento e ordenação exata mesmo com pequenas variações na revisão manual.
        /// </summary>
        private static string NormalizeCategoryCanonicalKey(string? category)
        {
            if (string.IsNullOrWhiteSpace(category))
                return FinancialDomainConstants.UncategorizedLabel.ToUpperInvariant();

            string decomposed = category.Trim().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(decomposed.Length);
            foreach (char c in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                    sb.Append(c);
            }

            string normalized = string.Join(' ', sb.ToString().Normalize(NormalizationForm.FormC).ToUpperInvariant()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries));

            return normalized switch
            {
                "CREDITOS" => "CREDITO",
                "SAQUES" => "SAQUE",
                "RESGATES" => "RESGATE",
                _ => normalized
            };
        }

        private static string FormatMovementDisplayLabel(string canonicalKey) => canonicalKey switch
        {
            "CREDITO" => "CRÉDITOS",
            "SAQUE" => "SAQUES",
            "RESGATE" => "RESGATES",
            _ => canonicalKey
        };

        /// <summary>
        /// Determina o nome do arquivo Excel utilizando o mês predominante (moda) dos lançamentos,
        /// evitando que uma única transação isolada de fim do mês anterior (ex.: 30/10 ou 31/10)
        /// rotule erroneamente um extrato inteiro de Novembro como Outubro.
        /// </summary>
        private string CreateXlsArchiveName(string prefix, List<SpendingData> spendingDataList)
        {
            var validDates = spendingDataList
                .Select(x => (Item: x, ParsedDate: ParseTransactionDateOrMin(x.Date)))
                .Where(x => x.ParsedDate != DateTime.MinValue)
                .ToList();

            if (validDates.Count == 0)
                return ExcelLayoutConstants.FallbackArchiveName;

            var predominantMonth = validDates
                .GroupBy(x => (x.ParsedDate.Year, x.ParsedDate.Month))
                .OrderByDescending(g => g.Count())
                .ThenByDescending(g => g.Key.Year)
                .ThenByDescending(g => g.Key.Month)
                .First();

            DateTime archiveDate = new(predominantMonth.Key.Year, predominantMonth.Key.Month, 1);

            int monthOffset = _bankParserFactory.GetCompetencyMonthOffset(predominantMonth.First().Item.Bank);
            if (monthOffset != 0)
            {
                archiveDate = archiveDate.AddMonths(monthOffset);
            }

            string monthName = archiveDate.ToString("MMMM", PtBrCulture).ToUpper(PtBrCulture);
            return $"{prefix}-Extrato-{archiveDate.Month:00}-{monthName}-{archiveDate.Year}.xlsx";
        }

        private static DateTime ParseTransactionDateOrMin(string? rawDate)
        {
            if (string.IsNullOrWhiteSpace(rawDate))
                return DateTime.MinValue;

            if (DateTime.TryParseExact(rawDate.Trim(), ExcelLayoutConstants.AcceptedDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact))
                return exact;

            if (DateTime.TryParse(rawDate.Trim(), PtBrCulture, DateTimeStyles.None, out var parsed))
                return parsed;

            return DateTime.MinValue;
        }

        private static DateTime ParseExcelDateCell(object cellValue, string formattedText)
        {
            if (cellValue is DateTime dt)
                return dt;

            if (cellValue is double oaDate)
                return DateTime.FromOADate(oaDate);

            return ParseTransactionDateOrMin(formattedText);
        }

        private static decimal ParseExcelDecimalCell(object cellValue, string formattedText)
        {
            if (cellValue is decimal dec) return dec;
            if (cellValue is double dbl) return Convert.ToDecimal(dbl);
            if (cellValue is int i) return i;
            if (cellValue is long l) return l;

            string cleaned = formattedText.Replace("R$", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();

            if (decimal.TryParse(cleaned, NumberStyles.Any, PtBrCulture, out var br))
                return br;

            if (decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var inv))
                return inv;

            return 0m;
        }

        private static bool ParseExcelBoolCell(object? cellValue, bool defaultValue)
        {
            if (cellValue == null) return defaultValue;
            if (cellValue is bool b) return b;

            string text = cellValue.ToString()?.Trim() ?? string.Empty;
            if (bool.TryParse(text, out bool parsed)) return parsed;
            if (text.Equals("SIM", StringComparison.OrdinalIgnoreCase) || text == "1") return true;
            if (text.Equals("NÃO", StringComparison.OrdinalIgnoreCase) || text.Equals("NAO", StringComparison.OrdinalIgnoreCase) || text == "0") return false;

            return defaultValue;
        }

        #endregion Helpers de Normalização, Data e Conversão
    }
}
