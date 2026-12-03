using Financial.Analyzer.Contracts.Constants;
using Microsoft.Extensions.Logging.Abstractions;
using Server.Api.Infrastructure;
using Server.Api.Models;
using Server.Api.Orchestration.Contracts;
using Server.Api.Parsers;
using System.Globalization;
using System.Text;
using Xunit;

namespace Financial.Analyzer.Tests;

public class BankParsersTests
{
    static BankParsersTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    [Theory]
    [InlineData("25,00", 25.00)]
    [InlineData("-1.250,50", -1250.50)]
    [InlineData("- 2.410,30", -2410.30)]
    [InlineData("1,250.50", 1250.50)]
    [InlineData("25.00", 25.00)]
    [InlineData("150,00-", -150.00)]
    [InlineData("R$ 89,90", 89.90)]
    public void DataSanitizer_ShouldDetectDecimalSeparatorWithoutMultiplyingBy100(string raw, double expected)
    {
        var sanitizer = new DataSanitizerService();

        bool ok = sanitizer.TryParseDecimal(raw, CultureInfo.InvariantCulture, out decimal parsed);

        Assert.True(ok);
        Assert.Equal((decimal)expected, parsed);
    }

    [Fact]
    public async Task NubankParser_ShouldInvertCardInvoiceSigns_AndParseBrazilianQuotedDecimals()
    {
        var sanitizer = new DataSanitizerService();
        var parser = new NubankParser(sanitizer);
        var factory = new BankParserFactory(new IBankParser[] { parser });
        var statementService = new StatementService(factory, NullLogger<StatementService>.Instance);

        string csv = string.Join("\n", new[]
        {
            "date,title,amount",
            "2026-11-26,Quitanda Guerreiro,\"25,00\"",
            "2026-11-09,Pagamento recebido,\"- 2.410,30\""
        });

        using var file = new UploadedFileContent("Nubank_2026-12-08.csv", new MemoryStream(Encoding.UTF8.GetBytes(csv)));
        var (transactions, audit) = await statementService.ProcessCsvFilesAsync(new[] { file });

        Assert.Equal(2, transactions.Count);
        Assert.Equal(-25.00m, transactions[0].Value);
        Assert.Equal(2410.30m, transactions[1].Value);
        Assert.Equal(0, audit.TotalErrorRows);
    }

    [Fact]
    public void CsvLineParser_ShouldPreserveDelimitersInsideQuotes()
    {
        string line = "\"05/06/2026\",\"0001\",\"PAGAMENTO PIX - LOJA A, LTDA\",\"0\",\"0\",\"-1.250,50\"";

        var fields = CsvLineParser.SplitLine(line, ',');

        Assert.Equal(6, fields.Count);
        Assert.Equal("PAGAMENTO PIX - LOJA A, LTDA", fields[2]);
        Assert.Equal("-1.250,50", fields[5]);
    }

    [Fact]
    public async Task BbBankParser_ShouldParseValidRows_IgnoreBalanceRows_AndAuditBrokenLines()
    {
        var sanitizer = new DataSanitizerService();
        var parser = new BbBankParser(sanitizer);
        var factory = new BankParserFactory(new IBankParser[] { parser });
        var statementService = new StatementService(factory, NullLogger<StatementService>.Instance);

        string csv = string.Join("\n", new[]
        {
            "\"Data\",\"Dependencia Origem\",\"Histórico\",\"Data do Balancete\",\"Número do documento\",\"Valor\"",
            "\"00/00/0000\",\"0000\",\"Saldo Anterior\",\"\",\"0\",\"1000.00\"",
            "\"05/06/2026\",\"0001\",\"Padaria Pão Quente, Ltda\",\"\",\"123\",\"-42.50\"",
            "\"DATA_ERRADA\",\"0001\",\"Linha Corrompida\",\"\",\"124\",\"-10.00\""
        });

        byte[] latin1Bytes = Encoding.GetEncoding("iso-8859-1").GetBytes(csv);
        using var file = new UploadedFileContent("extrato-bb.csv", new MemoryStream(latin1Bytes));

        var (transactions, audit) = await statementService.ProcessCsvFilesAsync(new[] { file });

        Assert.Single(transactions);
        Assert.Equal(BankCodes.BancoDoBrasil, transactions[0].OriginBank);
        Assert.Equal("Padaria Pão Quente, Ltda", transactions[0].Description);
        Assert.Equal(-42.50m, transactions[0].Value);
        Assert.Equal(new DateTime(2026, 6, 5), transactions[0].Date);

        Assert.Equal(1, audit.TotalTransactionsImported);
        Assert.Equal(1, audit.TotalIgnoredRows);
        Assert.Equal(1, audit.TotalErrorRows);
        Assert.Equal(4, audit.FileSummaries[0].Errors[0].LineNumber);
    }

    [Fact]
    public async Task BbNewLayoutBankParser_ShouldCombineLaunchAndDetails_AndIgnoreDailyBalanceRows()
    {
        var sanitizer = new DataSanitizerService();
        var factory = new BankParserFactory(new IBankParser[]
        {
            new BbBankParser(sanitizer),
            new BbNewLayoutBankParser(sanitizer)
        });
        var statementService = new StatementService(factory, NullLogger<StatementService>.Instance);

        string csv = string.Join("\n", new[]
        {
            "\"Data\",\"Lançamento\",\"Detalhes\",\"N° documento\",\"Valor\",\"Tipo Lançamento\"",
            "\"30/10/2026\",\"Saldo Anterior\",\"\",\"\",\"1.621,00\",\"\"",
            "\"09/11/2026\",\"Pagamento de Boleto\",\"NU PAGAMENTOS SA\",\"110901\",\"-2.410,30\",\"Saída\"",
            "\"09/11/2026\",\"Saldo do dia\",\"\",\"\",\"247,57\",\"\"",
            "\"30/11/2026\",\"Benefício INSS\",\"\",\"72971605\",\"1.621,00\",\"Entrada\"",
            "\"30/11/2026\",\"S A L D O\",\"\",\"\",\"0,00\",\"\""
        });

        using var file = new UploadedFileContent("extrato_112026.csv", new MemoryStream(Encoding.UTF8.GetBytes(csv)));
        var (transactions, audit) = await statementService.ProcessCsvFilesAsync(new[] { file });

        Assert.Equal(2, transactions.Count);
        Assert.Equal(BankCodes.BancoDoBrasil, transactions[0].OriginBank);
        Assert.Equal("Pagamento de Boleto - NU PAGAMENTOS SA", transactions[0].Description);
        Assert.Equal(-2410.30m, transactions[0].Value);
        Assert.Equal("Benefício INSS", transactions[1].Description);
        Assert.Equal(1621.00m, transactions[1].Value);

        Assert.Equal(2, audit.TotalTransactionsImported);
        Assert.Equal(3, audit.TotalIgnoredRows);
        Assert.Equal(0, audit.TotalErrorRows);
    }

    [Fact]
    public async Task CustomBankParser_ShouldPlugIntoPipelineWithoutChangingStatementService()
    {
        var sanitizer = new DataSanitizerService();
        var customParser = new SampleCustomBankParser(sanitizer);
        var factory = new BankParserFactory(new IBankParser[] { customParser });
        var statementService = new StatementService(factory, NullLogger<StatementService>.Instance);

        string csv = "data_lancamento;estabelecimento;valor_brl\n10/06/2026;Farmácia Central;89,90";
        using var file = new UploadedFileContent("fatura-custom.csv", new MemoryStream(Encoding.UTF8.GetBytes(csv)));

        var (transactions, audit) = await statementService.ProcessCsvFilesAsync(new[] { file });

        Assert.Single(transactions);
        Assert.Equal("CUSTOM", transactions[0].OriginBank);
        // InvertSign = true converte compra positiva de fatura em débito negativo
        Assert.Equal(-89.90m, transactions[0].Value);
        Assert.Equal(0, audit.TotalErrorRows);
    }

    /// <summary>
    /// Exemplo mínimo de como um novo banco (fatura com sinal invertido) é adicionado herdando de BaseBankCsvParser.
    /// </summary>
    private sealed class SampleCustomBankParser : BaseBankCsvParser
    {
        public SampleCustomBankParser(Server.Api.Infrastructure.Interface.IDataSanitizerService sanitizer) : base(sanitizer) { }
        public override string BankCode => "CUSTOM";
        protected override bool InvertSign => true;
        protected override string[] DateFormats => new[] { "dd/MM/yyyy" };
        protected override CultureInfo NumberCulture => new("pt-BR");
        protected override string[] RequiredHeaderColumns => new[] { "data_lancamento", "estabelecimento", "valor_brl" };
        protected override string[] DateColumnAliases => new[] { "data_lancamento" };
        protected override string[] DescriptionColumnAliases => new[] { "estabelecimento" };
        protected override string[] ValueColumnAliases => new[] { "valor_brl" };
    }
}
