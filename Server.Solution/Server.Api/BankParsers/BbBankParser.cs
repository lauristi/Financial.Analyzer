using Financial.Analyzer.Contracts.Constants;
using Server.Api.Infrastructure.Interface;
using System.Globalization;
using System.Text;

namespace Server.Api.Parsers
{
    /// <summary>
    /// Parser para extratos de conta corrente do Banco do Brasil (.csv em UTF-8 ou ISO-8859-1).
    /// Ignora explicitamente linhas de abertura/fechamento de saldo ("Saldo Anterior" e "S A L D O").
    /// </summary>
    public sealed class BbBankParser : BaseBankCsvParser
    {
        public BbBankParser(IDataSanitizerService sanitizer) : base(sanitizer)
        {
        }

        public override string BankCode => BankCodes.BancoDoBrasil;

        // Fallback para extratos legados do BB em Latin1; arquivos UTF-8 válidos são detectados automaticamente no StatementService
        public override Encoding FileEncoding => Encoding.GetEncoding("iso-8859-1");

        // Como "Saldo Anterior" (mês anterior) já é ignorado, a 1ª transação válida já representa o mês correto
        public override int CompetencyMonthOffset => 0;

        protected override string[] DateFormats => new[] { "dd/MM/yyyy", "dd-MM-yyyy" };
        protected override CultureInfo NumberCulture => CultureInfo.InvariantCulture;

        protected override string[] RequiredHeaderColumns => new[] { "Data", "Dependencia Origem", "Valor" };
        protected override string[] DateColumnAliases => new[] { "Data" };
        protected override string[] DescriptionColumnAliases => new[] { "Historico", "Histórico", "Descricao", "Descrição", "Lancamento", "Lançamento" };
        protected override string[] ValueColumnAliases => new[] { "Valor" };

        protected override bool IsIgnorableRow(string rawDate, string rawDescription, string rawValue)
        {
            string descNorm = Sanitizer.NormalizeForComparison(rawDescription);

            return rawDate == "00/00/0000"
                || descNorm.StartsWith("SALDO ANTERIOR", StringComparison.Ordinal)
                || descNorm == "S A L D O"
                || descNorm == "SALDO";
        }
    }
}
