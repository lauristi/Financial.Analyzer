using Server.Api.Models;

namespace Server.Api.Services.Interfaces
{
    /// <summary>
    /// Gerencia a leitura, atualização atômica e download da planilha de regras conhecidas (expenses.xlsx).
    /// </summary>
    public interface IExpenseService
    {
        Task<List<Expense>> GetAllAsync(CancellationToken cancellationToken = default);
        Task SaveFileAsync(UploadedFileContent file, CancellationToken cancellationToken = default);
        Task<byte[]?> GetRawFileAsync(CancellationToken cancellationToken = default);
    }
}
