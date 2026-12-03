using Financial.Analyzer.Contracts.Constants;
using Financial.Analyzer.Contracts.Enums;
using Financial.Analyzer.Contracts.Models;
using OfficeOpenXml;
using OfficeOpenXml.Style;
using Server.Api.Constants;
using Server.Api.Models;
using Server.Api.Orchestration.Interface;
using Server.Api.Parsers;
using System.Drawing;
using System.Globalization;

namespace Server.Api.Orchestration.Contracts
{
    /// <summary>
    /// Gera e lê as planilhas Excel (.xlsx) 100% em memória (stateless) utilizando EPPlus.
    /// Aplica uma paleta pastel suave (<see cref="ExcelThemeConstants"/>) agrupando visualmente
    /// blocos financeiros, metadados de IA e colunas de rastreabilidade.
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
                cell.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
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

            // 3. Formatação global, AutoFilter e ajuste de larguras com margem de respiro
            int lastRow = currentRow - 1;
            if (lastRow >= 2)
            {
                var valueRange = worksheet.Cells[2, ExcelLayoutConstants.PreFormColumns.Value, lastRow, ExcelLayoutConstants.PreFormColumns.Value];
                valueRange.Style.Numberformat.Format = ExcelThemeConstants.CurrencyFormat;

                worksheet.Cells[1, 1, lastRow, headers.Length].AutoFilter = true;
                AutoFitWithPadding(worksheet, headers.Length, extraPadding: 3.5);
            }

            // Mantém largura controlada para a justificativa longa da IA e coluna de controle discreta
            worksheet.Column(ExcelLayoutConstants.PreFormColumns.IaExplanation).Width = 48;
            worksheet.Column(ExcelLayoutConstants.PreFormColumns.IaExplanation).Style.WrapText = true;
            worksheet.Column(ExcelLayoutConstants.PreFormColumns.FinancialType).Width = 8;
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

                DateTime parsedDate = ParseExcelDateCell(dateVal, worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Date].Text);
                decimal parsedAmount = ParseExcelDecimalCell(amountVal, worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Value].Text);

                object? isCreditCell = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.IsCredit].Value;
                bool isCredit = ParseExcelBoolCell(isCreditCell, defaultValue: parsedAmount > 0);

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

            var groupedData = statementResponse.SpendingDataList
                .OrderBy(x => x.Category)
                .ThenBy(x => ParseTransactionDateOrMin(x.Date))
                .GroupBy(x => string.IsNullOrWhiteSpace(x.Category)
                    ? FinancialDomainConstants.UncategorizedLabel
                    : x.Category.Trim());

            int currentRow = 1;

            foreach (var group in groupedData)
            {
                CreateFinalGroupHeader(outSheet, currentRow, group.Key.ToUpperInvariant());
                currentRow++;

                int startRow = currentRow;
                int indexInGroup = 0;

                foreach (var item in group)
                {
                    outSheet.Row(currentRow).Height = ExcelThemeConstants.DataRowHeight;

                    outSheet.Cells[currentRow, ExcelLayoutConstants.FinalColumns.Date].Value = item.Date;
                    outSheet.Cells[currentRow, ExcelLayoutConstants.FinalColumns.Bank].Value = item.Bank;
                    outSheet.Cells[currentRow, ExcelLayoutConstants.FinalColumns.Subject].Value = item.Subject;
                    outSheet.Cells[currentRow, ExcelLayoutConstants.FinalColumns.Category].Value = item.Category;
                    outSheet.Cells[currentRow, ExcelLayoutConstants.FinalColumns.CategoryOwner].Value = item.CategoryOwner;
                    outSheet.Cells[currentRow, ExcelLayoutConstants.FinalColumns.Value].Value = Math.Abs(item.Value);
                    outSheet.Cells[currentRow, ExcelLayoutConstants.FinalColumns.Value].Style.Numberformat.Format = ExcelThemeConstants.CurrencyFormat;
                    outSheet.Cells[currentRow, ExcelLayoutConstants.FinalColumns.Score].Value = item.Score;

                    ApplyFinalDataRowStyle(outSheet, currentRow, item, isAlternateRow: indexInGroup % 2 == 1);

                    currentRow++;
                    indexInGroup++;
                }

                CreateFinalGroupSummary(outSheet, startRow, currentRow);
                currentRow += 2;
            }

            if (outSheet.Dimension != null)
            {
                AutoFitWithPadding(outSheet, ExcelLayoutConstants.FinalColumns.Score, extraPadding: 3.5);
                outSheet.Column(ExcelLayoutConstants.FinalColumns.Value).Width = Math.Max(outSheet.Column(ExcelLayoutConstants.FinalColumns.Value).Width, 17);
            }

            // Aba adicional: Novas Regras Sugeridas (pronta para copiar/colar em expenses.xlsx)
            if (statementResponse.SuggestedRules.Count > 0)
            {
                AppendSuggestedRulesSheet(outputPackage, statementResponse.SuggestedRules);
            }

            outputPackage.Workbook.Calculate();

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
            worksheet.View.ShowGridLines = true;
        }

        private static (Color Bg, Color Text) ResolvePreFormHeaderPalette(int col)
        {
            // Colunas 1–7: Dados financeiros principais (Azul pastel)
            if (col <= ExcelLayoutConstants.PreFormColumns.Score)
                return (ExcelThemeConstants.HeaderFinanceBg, ExcelThemeConstants.HeaderFinanceText);

            // Colunas 8–10: Metadados de Inteligência Artificial (Lavanda pastel)
            if (col <= ExcelLayoutConstants.PreFormColumns.IaExplanation)
                return (ExcelThemeConstants.HeaderAiBg, ExcelThemeConstants.HeaderAiText);

            // Colunas 11–13: Controle / Rastreabilidade (Slate pastel neutro)
            return (ExcelThemeConstants.HeaderMetaBg, ExcelThemeConstants.HeaderMetaText);
        }

        private static void ApplyPreFormRowStyle(ExcelWorksheet worksheet, int row, int totalColumns, SpendingData item)
        {
            var rowRange = worksheet.Cells[row, 1, row, totalColumns];
            rowRange.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
            rowRange.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
            rowRange.Style.Border.Bottom.Color.SetColor(ExcelThemeConstants.BorderSoft);

            // 1. Fundo base da linha: destaque amarelo manteiga se possível duplicata, senão zebra suave
            if (item.IsPossibleDuplicate)
            {
                ApplySolidFill(rowRange, ExcelThemeConstants.DuplicateRowBg);
            }
            else if (row % 2 == 1)
            {
                ApplySolidFill(rowRange, ExcelThemeConstants.ZebraRowBg);
            }

            // 2. Alinhamentos consistentes
            worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Date].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Bank].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Value].Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
            worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Score].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.ConfidenceLevel].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.IsCredit].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.FinancialType].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.IsPossibleDuplicate].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;

            // 3. Coluna Categoria: destaca "???" em âmbar suave para atenção imediata na revisão humana
            var categoryCell = worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Category];
            if (string.IsNullOrWhiteSpace(item.Category) || item.Category == FinancialDomainConstants.PendingCategory)
            {
                ApplySolidFill(categoryCell, ExcelThemeConstants.PendingBg);
                categoryCell.Style.Font.Color.SetColor(ExcelThemeConstants.PendingText);
                categoryCell.Style.Font.Bold = true;
            }

            // 4. Coluna Valor: créditos em verde-menta pastel; débitos em carmim suave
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

            // 5. Coluna Score em pílula pastel
            ApplyScorePillStyle(worksheet.Cells[row, ExcelLayoutConstants.PreFormColumns.Score], item.Score);

            // 6. Bloco de IA (colunas 8–10): lavanda ultra-suave quando classificado pela IA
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

            // 7. Bloco de Controle (Crédito?, Tipo, Duplicata?)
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

            outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Date].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Bank].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Value].Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
            outSheet.Cells[row, ExcelLayoutConstants.FinalColumns.Score].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;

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
                cell.Style.HorizontalAlignment = col == 4 ? ExcelHorizontalAlignment.Center : ExcelHorizontalAlignment.Left;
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
                sheet.Cells[row, 4].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;

                var range = sheet.Cells[row, 1, row, 4];
                range.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
                range.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
                range.Style.Border.Bottom.Color.SetColor(ExcelThemeConstants.BorderSoft);

                if (row % 2 == 1)
                    ApplySolidFill(range, ExcelThemeConstants.ZebraRowBg);

                row++;
            }

            sheet.Cells[1, 1, row - 1, 4].AutoFilter = true;
            AutoFitWithPadding(sheet, 4, extraPadding: 4);
            sheet.View.FreezePanes(2, 1);
        }

        private static void CreateFinalGroupHeader(ExcelWorksheet outSheet, int actualRow, string title)
        {
            outSheet.Row(actualRow).Height = ExcelThemeConstants.GroupHeaderRowHeight;

            string[] headers = actualRow == 1
                ? new[] { "DATA", "BANCO", title, "CATEGORIA", "DONO", "VALOR", "SCORE" }
                : new[] { "", "", title, "", "", "", "" };

            for (int col = 0; col < headers.Length; col++)
            {
                var cell = outSheet.Cells[actualRow, col + 1];
                cell.Value = headers[col];
                cell.Style.Font.Bold = true;
                cell.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
                ApplySolidFill(cell, ExcelThemeConstants.FinalGroupHeaderBg);
                cell.Style.Font.Color.SetColor(ExcelThemeConstants.FinalGroupHeaderText);
                cell.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
                cell.Style.Border.Bottom.Color.SetColor(ExcelThemeConstants.BorderHeader);

                cell.Style.HorizontalAlignment = col switch
                {
                    0 or 1 or 6 => ExcelHorizontalAlignment.Center,
                    5 => ExcelHorizontalAlignment.Right,
                    _ => ExcelHorizontalAlignment.Left
                };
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

            var sumRange = outSheet.Cells[startRow, ExcelLayoutConstants.FinalColumns.Value, currentRow - 1, ExcelLayoutConstants.FinalColumns.Value].Address;
            var totalCell = outSheet.Cells[currentRow, ExcelLayoutConstants.FinalColumns.Value];
            totalCell.Formula = $"SUM({sumRange})";
            totalCell.Style.Numberformat.Format = ExcelThemeConstants.CurrencyFormat;
            totalCell.Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
        }

        private static void ApplySolidFill(ExcelRange range, Color color)
        {
            range.Style.Fill.PatternType = ExcelFillStyle.Solid;
            range.Style.Fill.BackgroundColor.SetColor(color);
        }

        private static void AutoFitWithPadding(ExcelWorksheet worksheet, int columnCount, double extraPadding)
        {
            worksheet.Cells[worksheet.Dimension.Address].AutoFitColumns();

            for (int col = 1; col <= columnCount; col++)
            {
                worksheet.Column(col).Width = Math.Min(65, worksheet.Column(col).Width + extraPadding);
            }
        }

        #endregion Helpers Visuais (Paleta Pastel)

        #region Helpers de Data e Conversão

        private string CreateXlsArchiveName(string prefix, List<SpendingData> spendingDataList)
        {
            var earliest = spendingDataList
                .Select(x => (Item: x, ParsedDate: ParseTransactionDateOrMin(x.Date)))
                .Where(x => x.ParsedDate != DateTime.MinValue)
                .OrderBy(x => x.ParsedDate)
                .FirstOrDefault();

            if (earliest.Item == null)
                return ExcelLayoutConstants.FallbackArchiveName;

            DateTime archiveDate = earliest.ParsedDate;

            int monthOffset = _bankParserFactory.GetCompetencyMonthOffset(earliest.Item.Bank);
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

        #endregion Helpers de Data e Conversão
    }
}
