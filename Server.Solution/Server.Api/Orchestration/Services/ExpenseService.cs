using Financial.Analyzer.Contracts.Constants;
using OfficeOpenXml;
using Server.Api.Constants;
using Server.Api.Models;
using Server.Api.Services.Interfaces;

namespace Server.Api.Services
{
    /// <summary>
    /// Gerencia o catálogo local de despesas conhecidas (Archives/expenses.xlsx).
    /// Utiliza bloqueio assíncrono (<see cref="SemaphoreSlim"/>) e escrita atômica via arquivo temporário
    /// para evitar corrupção em acessos simultâneos sem exigir banco de dados.
    /// </summary>
    public class ExpenseService : IExpenseService
    {
        // Semáforo estático protege o mesmo arquivo físico entre requisições concorrentes
        private static readonly SemaphoreSlim FileLock = new(1, 1);

        private readonly string _filePath;

        public ExpenseService(string appRootPath)
        {
            _filePath = Path.Combine(
                appRootPath,
                ExcelLayoutConstants.ArchivesFolderName,
                FinancialDomainConstants.DefaultExpensesFileName);
        }

        public async Task<List<Expense>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            await FileLock.WaitAsync(cancellationToken);
            try
            {
                var expenses = new List<Expense>();

                if (!File.Exists(_filePath))
                    return expenses;

                // Lê os bytes uma única vez para memória, evitando travar o arquivo em disco
                byte[] fileBytes = await File.ReadAllBytesAsync(_filePath, cancellationToken);
                using var stream = new MemoryStream(fileBytes);
                using var package = new ExcelPackage(stream);

                var worksheet = package.Workbook.Worksheets.FirstOrDefault();
                if (worksheet == null)
                    return expenses;

                int rowCount = worksheet.Dimension?.Rows ?? 0;

                for (int row = 2; row <= rowCount; row++)
                {
                    string? origin = worksheet.Cells[row, 1].Value?.ToString()?.Trim();
                    string? group = worksheet.Cells[row, 2].Value?.ToString()?.Trim();
                    string? subGroup = worksheet.Cells[row, 3].Value?.ToString()?.Trim();

                    if (string.IsNullOrWhiteSpace(origin))
                        continue;

                    expenses.Add(new Expense
                    {
                        Origin = origin,
                        Group = group ?? string.Empty,
                        SubGroup = subGroup ?? string.Empty
                    });
                }

                return expenses;
            }
            finally
            {
                FileLock.Release();
            }
        }

        public async Task SaveFileAsync(UploadedFileContent file, CancellationToken cancellationToken = default)
        {
            if (file?.Content == null)
                return;

            await FileLock.WaitAsync(cancellationToken);
            try
            {
                var directory = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                // Escrita atômica: grava primeiro em .tmp e substitui o destino somente após sucesso total
                string tempFilePath = $"{_filePath}.{Guid.NewGuid():N}.tmp";

                try
                {
                    if (file.Content.CanSeek)
                        file.Content.Position = 0;

                    await using (var targetStream = new FileStream(tempFilePath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        await file.Content.CopyToAsync(targetStream, cancellationToken);
                    }

                    File.Move(tempFilePath, _filePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempFilePath))
                        File.Delete(tempFilePath);
                }
            }
            finally
            {
                FileLock.Release();
            }
        }

        public async Task<byte[]?> GetRawFileAsync(CancellationToken cancellationToken = default)
        {
            await FileLock.WaitAsync(cancellationToken);
            try
            {
                if (!File.Exists(_filePath))
                    return null;

                return await File.ReadAllBytesAsync(_filePath, cancellationToken);
            }
            finally
            {
                FileLock.Release();
            }
        }
    }
}
