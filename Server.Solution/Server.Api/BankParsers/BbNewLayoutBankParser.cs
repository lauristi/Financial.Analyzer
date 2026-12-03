using Financial.Analyzer.Contracts.Constants;
using Server.Api.Infrastructure.Interface;
using System.Globalization;
using System.Text;

namespace Server.Api.Parsers
{
    /// <summary>
    /// Parser para o novo layout de extrato de conta corrente do Banco do Brasil
    /// (cabeçalho: "Data","Lançamento","Detalhes","N° documento","Valor","Tipo Lançamento").
    /// Recompõe "Lançamento - Detalhes" para manter 100% de compatibilidade com as regras de expenses.xlsx
    /// e ignora linhas de saldo diário/anterior ("Saldo do dia", "Saldo Anterior", "S A L D O").
    /// </summary>
    public sealed class BbNewLayoutBankParser : BaseBankCsvParser
    {
        public BbNewLayoutBankParser(IDataSanitizerService sanitizer) : base(sanitizer)
        {
        }

        public override string BankCode => BankCodes.BancoDoBrasil;
        public override Encoding FileEncoding => Encoding.GetEncoding("iso-8859-1");
        public override int CompetencyMonthOffset => 0;

        protected override string[] DateFormats => new[] { "dd/MM/yyyy", "dd-MM-yyyy" };
        protected override CultureInfo NumberCulture => new("pt-BR");

        protected override string[] RequiredHeaderColumns => new[] { "Data", "Lancamento", "Detalhes", "Valor", "Tipo Lancamento" };
        protected override string[] DateColumnAliases => new[] { "Data" };
        protected override string[] DescriptionColumnAliases => new[] { "Lancamento", "Lançamento" };
        protected override string[] SecondaryDescriptionColumnAliases => new[] { "Detalhes" };
        protected override string[] ValueColumnAliases => new[] { "Valor" };

        protected override bool IsIgnorableRow(string rawDate, string rawDescription, string rawValue)
        {
            string descNorm = Sanitizer.NormalizeForComparison(rawDescription);

            return rawDate == "00/00/0000"
                || descNorm.StartsWith("SALDO ANTERIOR", StringComparison.Ordinal)
                || descNorm.StartsWith("SALDO DO DIA", StringComparison.Ordinal)
                || descNorm == "S A L D O"
                || descNorm == "SALDO";
        }
    }
}
