using System.Text;

namespace Server.Api.Parsers
{
    /// <summary>
    /// Leitor CSV compatível com a RFC 4180 (sem dependências externas).
    /// Garante que vírgulas ou ponto-e-vírgula dentro de campos entre aspas
    /// (ex.: "PAGAMENTO PIX - LOJA A, LTDA" ou "-1.250,50") não quebrem o alinhamento das colunas.
    /// </summary>
    public static class CsvLineParser
    {
        public static List<string> SplitLine(string line, char delimiter)
        {
            var fields = new List<string>();
            if (line == null)
                return fields;

            var current = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];

                if (c == '"')
                {
                    // Aspas duplicadas ("") dentro de campo entre aspas representam uma aspa literal
                    if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = !inQuotes;
                    }
                }
                else if (c == delimiter && !inQuotes)
                {
                    fields.Add(current.ToString().Trim());
                    current.Clear();
                }
                else
                {
                    current.Append(c);
                }
            }

            fields.Add(current.ToString().Trim());
            return fields;
        }

        /// <summary>
        /// Detecta o delimitador provável de uma linha de cabeçalho (';' vs ',') fora de aspas.
        /// </summary>
        public static char DetectDelimiter(string headerLine)
        {
            int semicolons = CountOutsideQuotes(headerLine, ';');
            int commas = CountOutsideQuotes(headerLine, ',');
            return semicolons >= commas && semicolons > 0 ? ';' : ',';
        }

        private static int CountOutsideQuotes(string text, char target)
        {
            bool inQuotes = false;
            int count = 0;

            foreach (char c in text)
            {
                if (c == '"') inQuotes = !inQuotes;
                else if (c == target && !inQuotes) count++;
            }

            return count;
        }
    }
}
