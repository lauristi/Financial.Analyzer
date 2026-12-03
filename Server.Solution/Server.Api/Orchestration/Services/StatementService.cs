using Financial.Analyzer.Contracts.Constants;
using Financial.Analyzer.Contracts.Models;
using Microsoft.Extensions.Logging;
using Server.Api.Models;
using Server.Api.Orchestration.Interface;
using Server.Api.Parsers;
using System.Text;

namespace Server.Api.Orchestration.Contracts
{
    /// <summary>
    /// Orquestra a leitura de múltiplos arquivos CSV bancários sem acoplamento a bancos específicos.
    /// Detecta automaticamente se os bytes do arquivo são UTF-8 válidos antes de recorrer ao
    /// encoding de fallback do banco (ex.: ISO-8859-1), evitando corrupção de acentos.
    /// </summary>
    public class StatementService : IStatementService
    {
        private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        private readonly BankParserFactory _parserFactory;
        private readonly ILogger<StatementService> _logger;

        public StatementService(BankParserFactory parserFactory, ILogger<StatementService> logger)
        {
            _parserFactory = parserFactory ?? throw new ArgumentNullException(nameof(parserFactory));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task<(List<TransactionModel> Transactions, CsvImportAudit Audit)> ProcessCsvFilesAsync(
            IReadOnlyList<UploadedFileContent> files,
            CancellationToken cancellationToken = default)
        {
            var transactions = new List<TransactionModel>();
            var audit = new CsvImportAudit();

            foreach (var file in files)
            {
                if (file?.Content == null)
                    continue;

                using var bufferedStream = new MemoryStream();
                if (file.Content.CanSeek)
                    file.Content.Position = 0;

                await file.Content.CopyToAsync(bufferedStream, cancellationToken);
                if (bufferedStream.Length == 0)
                    continue;

                byte[] rawBytes = bufferedStream.ToArray();
                audit.TotalFilesProcessed++;

                // 1. Lê o cabeçalho inicial (UTF-8 estrito ou Latin1) para identificar o banco
                Encoding initialEncoding = ResolveSafeEncoding(rawBytes, Encoding.GetEncoding("iso-8859-1"));
                string? headerLine;
                using (var headerStream = new MemoryStream(rawBytes, writable: false))
                using (var headerReader = new StreamReader(headerStream, initialEncoding, detectEncodingFromByteOrderMarks: true))
                {
                    headerLine = await headerReader.ReadLineAsync(cancellationToken);
                }

                if (string.IsNullOrWhiteSpace(headerLine))
                {
                    audit.FileSummaries.Add(new CsvFileAuditSummary
                    {
                        FileName = file.FileName,
                        DetectedBank = BankCodes.Unknown,
                        IsSupported = false,
                        Errors = { new CsvLineIssue { LineNumber = 1, Reason = "Arquivo CSV vazio ou sem cabeçalho." } }
                    });
                    audit.TotalErrorRows++;
                    continue;
                }

                // 2. Localiza o parser adequado via Factory
                IBankParser? parser = _parserFactory.TryGetParser(headerLine);
                if (parser == null)
                {
                    _logger.LogWarning("Layout CSV não reconhecido no arquivo {FileName}. Cabeçalho: {Header}", file.FileName, headerLine);

                    audit.FileSummaries.Add(new CsvFileAuditSummary
                    {
                        FileName = file.FileName,
                        DetectedBank = BankCodes.Unknown,
                        IsSupported = false,
                        Errors = { new CsvLineIssue { LineNumber = 1, Reason = "Formato de cabeçalho bancário não suportado.", RawContent = headerLine } }
                    });
                    audit.TotalErrorRows++;
                    continue;
                }

                // 3. Preserva UTF-8 quando o arquivo já está em UTF-8 válido; caso contrário usa o encoding do banco (ex.: ISO-8859-1)
                Encoding selectedEncoding = ResolveSafeEncoding(rawBytes, parser.FileEncoding);

                using var dataStream = new MemoryStream(rawBytes, writable: false);
                using var reader = new StreamReader(dataStream, selectedEncoding, detectEncodingFromByteOrderMarks: true);

                string? bankHeaderLine = await reader.ReadLineAsync(cancellationToken) ?? headerLine;
                BankParseResult parseResult = await parser.ParseAsync(reader, bankHeaderLine, file.FileName, cancellationToken);

                transactions.AddRange(parseResult.Transactions);
                audit.FileSummaries.Add(parseResult.Audit);
                audit.TotalTransactionsImported += parseResult.Audit.ImportedCount;
                audit.TotalIgnoredRows += parseResult.Audit.IgnoredCount;
                audit.TotalErrorRows += parseResult.Audit.Errors.Count;

                _logger.LogInformation(
                    "Arquivo {FileName} ({Bank}, {Encoding}) processado: {Imported} importadas, {Ignored} ignoradas, {Errors} com erro.",
                    file.FileName, parser.BankCode, selectedEncoding.WebName, parseResult.Audit.ImportedCount, parseResult.Audit.IgnoredCount, parseResult.Audit.Errors.Count);
            }

            return (transactions, audit);
        }

        private static Encoding ResolveSafeEncoding(byte[] rawBytes, Encoding fallbackEncoding)
        {
            try
            {
                _ = StrictUtf8.GetString(rawBytes);
                return Encoding.UTF8;
            }
            catch (DecoderFallbackException)
            {
                return fallbackEncoding;
            }
        }
    }
}
