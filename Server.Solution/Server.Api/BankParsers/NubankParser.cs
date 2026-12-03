using Financial.Analyzer.Contracts.Constants;
using Server.Api.Infrastructure.Interface;
using System.Globalization;
using System.Text;

namespace Server.Api.Parsers
{
    /// <summary>
    /// Parser para faturas CSV do cartão Nubank (UTF-8 com cabeçalho date,title,amount).
    /// Na fatura Nubank, compras vêm com valor positivo (ex.: "25,04") e pagamentos/estornos vêm negativos
    /// (ex.: "- 2.410,30"); por isso <see cref="InvertSign"/> é habilitado para padronizar saídas como negativas.
    /// </summary>
    public sealed class NubankParser : BaseBankCsvParser
    {
        public NubankParser(IDataSanitizerService sanitizer) : base(sanitizer)
        {
        }

        public override string BankCode => BankCodes.Nubank;
        public override Encoding FileEncoding => Encoding.UTF8;

        // Compras na fatura Nubank vêm positivas; inverte para manter convenção: saída = negativo, crédito = positivo
        protected override bool InvertSign => true;

        protected override string[] DateFormats => new[] { "yyyy-MM-dd", "dd/MM/yyyy", "dd-MM-yyyy" };
        protected override CultureInfo NumberCulture => new("pt-BR");

        protected override string[] RequiredHeaderColumns => new[] { "date", "title", "amount" };
        protected override string[] DateColumnAliases => new[] { "date" };
        protected override string[] DescriptionColumnAliases => new[] { "title" };
        protected override string[] ValueColumnAliases => new[] { "amount" };
    }
}
