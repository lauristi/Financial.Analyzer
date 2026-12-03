using Financial.Analyzer.Contracts.Models;
using Server.Api.Infrastructure.Interface;
using Server.Api.Models;
using System.Globalization;
using System.Text;

namespace Server.Api.Parsers
{
    /// <summary>
    /// Classe base (Template Method) para parsers de CSV bancário.
    /// Centraliza toda a mecânica de leitura RFC 4180, mapeamento dinâmico de colunas por nome,
    /// conversão segura de data/valor e auditoria linha a linha.
    ///
    /// COMO ADICIONAR UM NOVO BANCO:
    /// 1. Crie uma classe herdando de <see cref="BaseBankCsvParser"/>;
    /// 2. Defina BankCode, FileEncoding, cabeçalhos obrigatórios e nomes de coluna;
    /// 3. Registre a nova classe no container de DI em Program.cs (AddScoped&lt;IBankParser, MeuBancoParser&gt;()).
    /// </summary>
    public abstract class BaseBankCsvParser : IBankParser
    {
        protected readonly IDataSanitizerService Sanitizer;

        protected BaseBankCsvParser(IDataSanitizerService sanitizer)
        {
            Sanitizer = sanitizer ?? throw new ArgumentNullException(nameof(sanitizer));
        }

        public abstract string BankCode { get; }
        public virtual Encoding FileEncoding => Encoding.UTF8;
        public virtual int CompetencyMonthOffset => 0;

        /// <summary>
        /// Quando verdadeiro, inverte o sinal do valor extraído (útil para faturas de cartão
        /// onde compras vêm positivas e estornos/pagamentos vêm negativos).
        /// </summary>
        protected virtual bool InvertSign => false;

        /// <summary>
        /// Formatos de data aceitos explicitamente para o banco (evita ambiguidade de cultura).
        /// </summary>
        protected abstract string[] DateFormats { get; }

        /// <summary>
        /// Cultura numérica principal utilizada nos valores do CSV do banco.
        /// </summary>
        protected virtual CultureInfo NumberCulture => CultureInfo.InvariantCulture;

        /// <summary>
        /// Nomes de coluna obrigatórios no cabeçalho para identificar que o CSV pertence a este banco.
        /// </summary>
        protected abstract string[] RequiredHeaderColumns { get; }

        /// <summary>
        /// Possíveis nomes da coluna de Data (normalizados sem acento/caixa).
        /// </summary>
        protected abstract string[] DateColumnAliases { get; }

        /// <summary>
        /// Possíveis nomes da coluna de Descrição/Histórico principal.
        /// </summary>
        protected abstract string[] DescriptionColumnAliases { get; }

        /// <summary>
        /// Opcional: coluna complementar de descrição (ex.: "Detalhes" no novo extrato do BB).
        /// Quando preenchida na linha, é concatenada como "{Principal} - {Complementar}"
        /// preservando compatibilidade com as regras de expenses.xlsx.
        /// </summary>
        protected virtual string[] SecondaryDescriptionColumnAliases => Array.Empty<string>();

        /// <summary>
        /// Possíveis nomes da coluna de Valor monetário.
        /// </summary>
        protected abstract string[] ValueColumnAliases { get; }

        /// <summary>
        /// Permite que cada banco declare linhas estruturais que devem ser contabilizadas como
        /// "ignoradas por regra" (ex.: "Saldo Anterior", "S A L D O", rodapés) em vez de erro.
        /// </summary>
        protected virtual bool IsIgnorableRow(string rawDate, string rawDescription, string rawValue) => false;

        public bool CanParse(string headerLine)
        {
            if (string.IsNullOrWhiteSpace(headerLine))
                return false;

            char delimiter = CsvLineParser.DetectDelimiter(headerLine);
            var normalizedHeaders = CsvLineParser.SplitLine(headerLine, delimiter)
                .Select(h => Sanitizer.NormalizeForComparison(h))
                .ToHashSet(StringComparer.Ordinal);

            return RequiredHeaderColumns
                .All(req => normalizedHeaders.Contains(Sanitizer.NormalizeForComparison(req)));
        }

        public async Task<BankParseResult> ParseAsync(
            StreamReader reader,
            string headerLine,
            string fileName,
            CancellationToken cancellationToken = default)
        {
            var result = new BankParseResult
            {
                Audit = new CsvFileAuditSummary
                {
                    FileName = fileName,
                    DetectedBank = BankCode,
                    IsSupported = true
                }
            };

            char delimiter = CsvLineParser.DetectDelimiter(headerLine);
            var columnMap = BuildColumnIndexMap(headerLine, delimiter);

            int dateIdx = ResolveColumnIndex(columnMap, DateColumnAliases, fallbackIndex: 0);
            int descIdx = ResolveColumnIndex(columnMap, DescriptionColumnAliases, fallbackIndex: 1);
            int secondaryDescIdx = TryResolveOptionalColumnIndex(columnMap, SecondaryDescriptionColumnAliases);
            int valueIdx = ResolveColumnIndex(columnMap, ValueColumnAliases, fallbackIndex: 2);

            int lineNumber = 1; // Linha 1 foi o cabeçalho
            string? line;

            while ((line = await reader.ReadLineAsync(cancellationToken)) != null)
            {
                lineNumber++;

                if (string.IsNullOrWhiteSpace(line))
                    continue;

                var fields = CsvLineParser.SplitLine(line, delimiter);
                int maxRequiredIdx = Math.Max(dateIdx, Math.Max(descIdx, valueIdx));

                if (fields.Count <= maxRequiredIdx)
                {
                    result.Audit.Errors.Add(new CsvLineIssue
                    {
                        LineNumber = lineNumber,
                        Reason = $"Quantidade de colunas insuficiente (encontradas: {fields.Count}, esperadas: >= {maxRequiredIdx + 1}).",
                        RawContent = TruncateRawLine(line)
                    });
                    continue;
                }

                string rawDate = fields[dateIdx];
                string primaryDesc = fields[descIdx];
                string secondaryDesc = secondaryDescIdx >= 0 && secondaryDescIdx < fields.Count
                    ? fields[secondaryDescIdx]
                    : string.Empty;

                // Combina descrição principal + detalhe complementar quando ambos estiverem presentes
                string rawDescription = !string.IsNullOrWhiteSpace(secondaryDesc)
                    ? $"{primaryDesc} - {secondaryDesc}"
                    : primaryDesc;

                string rawValue = fields[valueIdx];

                // Linhas informativas conhecidas (ex.: "Saldo Anterior") são contabilizadas como ignoradas
                if (IsIgnorableRow(rawDate, rawDescription, rawValue))
                {
                    result.Audit.IgnoredCount++;
                    continue;
                }

                if (!DateTime.TryParseExact(rawDate, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedDate))
                {
                    result.Audit.Errors.Add(new CsvLineIssue
                    {
                        LineNumber = lineNumber,
                        Reason = $"Data inválida '{rawDate}' para os formatos esperados ({string.Join(", ", DateFormats)}).",
                        RawContent = TruncateRawLine(line)
                    });
                    continue;
                }

                if (!Sanitizer.TryParseDecimal(rawValue, NumberCulture, out decimal parsedValue))
                {
                    result.Audit.Errors.Add(new CsvLineIssue
                    {
                        LineNumber = lineNumber,
                        Reason = $"Valor monetário inválido '{rawValue}'.",
                        RawContent = TruncateRawLine(line)
                    });
                    continue;
                }

                if (InvertSign)
                {
                    parsedValue = -parsedValue;
                }

                result.Transactions.Add(new TransactionModel
                {
                    Date = parsedDate,
                    Description = rawDescription,
                    Value = parsedValue,
                    OriginBank = BankCode
                });

                result.Audit.ImportedCount++;
            }

            return result;
        }

        private Dictionary<string, int> BuildColumnIndexMap(string headerLine, char delimiter)
        {
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            var headers = CsvLineParser.SplitLine(headerLine, delimiter);

            for (int i = 0; i < headers.Count; i++)
            {
                string key = Sanitizer.NormalizeForComparison(headers[i]);
                if (!string.IsNullOrEmpty(key) && !map.ContainsKey(key))
                {
                    map[key] = i;
                }
            }

            return map;
        }

        private int ResolveColumnIndex(Dictionary<string, int> columnMap, string[] aliases, int fallbackIndex)
        {
            int optional = TryResolveOptionalColumnIndex(columnMap, aliases);
            return optional >= 0 ? optional : fallbackIndex;
        }

        private int TryResolveOptionalColumnIndex(Dictionary<string, int> columnMap, string[] aliases)
        {
            foreach (var alias in aliases)
            {
                string key = Sanitizer.NormalizeForComparison(alias);
                if (columnMap.TryGetValue(key, out int index))
                {
                    return index;
                }
            }

            return -1;
        }

        private static string TruncateRawLine(string line)
            => line.Length <= 140 ? line : line[..140] + "...";
    }
}
