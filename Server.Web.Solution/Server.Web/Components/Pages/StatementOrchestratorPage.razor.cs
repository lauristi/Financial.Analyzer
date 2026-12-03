using Financial.Analyzer.Contracts.Constants;
using Financial.Analyzer.Contracts.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Server.Web.Service.Interface;
using Server.Web.Services.Interfaces;

namespace Server.Web.Components.Pages;

public partial class StatementOrchestratorPage : ComponentBase
{
    [Inject] protected IFinancialService FinancialService { get; set; } = default!;
    [Inject] protected IFileService FileService { get; set; } = default!;
    [Inject] protected IAlertService AlertService { get; set; } = default!;

    protected StatementResponse StatementResult { get; set; } = new();
    protected string ActiveTab { get; set; } = "main";
    protected string ActiveResultTab { get; set; } = "consolidated";

    // Switch "Análise por I.A. (Experimental)" inicia desligado por padrão (Off)
    protected bool UseAiAnalysis { get; set; } = false;

    protected bool HasAuditErrors => (StatementResult.ImportAudit?.TotalErrorRows ?? 0) > 0;

    protected int AuditAttentionCount =>
        (StatementResult.ImportAudit?.TotalErrorRows ?? 0) +
        (StatementResult.ImportAudit?.TotalPossibleDuplicates ?? 0);

    protected void ChangeTab(string tabName) => ActiveTab = tabName;

    protected void ChangeResultTab(string tabName) => ActiveResultTab = tabName;

    protected async Task ProcessStatementUpload(IReadOnlyList<IBrowserFile> files)
    {
        if (files == null || files.Count == 0)
            return;

        try
        {
            using var content = await CreateMultipartContentAsync(files, "files");
            var result = await FinancialService.ProcessStatementAsync(content, UseAiAnalysis);

            if (result.IsSuccess && result.Value != null)
            {
                StatementResult = result.Value;

                await DownloadExcelIfPresentAsync(result.Value);

                string toastStyle = string.IsNullOrWhiteSpace(result.Value.AiFallbackReason)
                    ? "toast-success"
                    : "toast-warning";

                await AlertService.Show(result.Message, toastStyle);
            }
            else
            {
                await AlertService.Show(result, "toast-danger");
            }
        }
        catch (Exception ex)
        {
            await AlertService.Show($"Erro ao processar extratos: {ex.Message}", "toast-danger");
        }
    }

    protected async Task ProcessExcelUpload(IReadOnlyList<IBrowserFile> files)
    {
        if (files == null || files.Count == 0)
            return;

        try
        {
            using var content = await CreateMultipartContentAsync(files, "file");
            var result = await FinancialService.UploadExcelAsync(content);

            if (result.IsSuccess && result.Value != null)
            {
                StatementResult = result.Value;

                await DownloadExcelIfPresentAsync(result.Value);
                await AlertService.Show(result.Message, "toast-success");
            }
            else
            {
                await AlertService.Show(result, "toast-danger");
            }
        }
        catch (Exception ex)
        {
            await AlertService.Show($"Erro ao processar pré-planilha: {ex.Message}", "toast-danger");
        }
    }

    protected async Task ProcessExpenseUpload(IReadOnlyList<IBrowserFile> files)
    {
        if (files == null || files.Count == 0)
            return;

        try
        {
            using var content = await CreateMultipartContentAsync(files, "file");
            var result = await FinancialService.UploadExpensesAsync(content);

            if (result.IsSuccess)
            {
                await AlertService.Show(result.Message, "toast-success");
            }
            else
            {
                await AlertService.Show(result, "toast-danger");
            }
        }
        catch (Exception ex)
        {
            await AlertService.Show($"Erro no envio do catálogo: {ex.Message}", "toast-danger");
        }
    }

    protected async Task DownloadExpensesAsync()
    {
        try
        {
            AlertService.ShowLoading($"Baixando {FinancialDomainConstants.DefaultExpensesFileName}...");
            var result = await FinancialService.DownloadExpensesAsync();

            if (result.IsSuccess && result.Value is { Length: > 0 })
            {
                await FileService.DownloadFileByteAsync(FinancialDomainConstants.DefaultExpensesFileName, result.Value);
                await AlertService.Show($"{FinancialDomainConstants.DefaultExpensesFileName} baixado com sucesso.", "toast-success");
            }
            else
            {
                await AlertService.Show(result, "toast-warning");
            }
        }
        catch (Exception ex)
        {
            await AlertService.Show($"Erro ao baixar despesas: {ex.Message}", "toast-danger");
        }
    }

    protected async Task RedownloadLastReportAsync()
    {
        if (!string.IsNullOrWhiteSpace(StatementResult.FileBase64))
        {
            await DownloadExcelIfPresentAsync(StatementResult);
        }
    }

    private async Task DownloadExcelIfPresentAsync(StatementResponse data)
    {
        if (string.IsNullOrWhiteSpace(data.FileBase64))
            return;

        byte[] fileBytes = Convert.FromBase64String(data.FileBase64);
        string fileName = !string.IsNullOrWhiteSpace(data.FileName)
            ? data.FileName
            : Path.GetFileName(data.FilePath);

        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = "extrato.xlsx";
        }

        await FileService.DownloadFileByteAsync(fileName, fileBytes);
    }

    private static async Task<MultipartFormDataContent> CreateMultipartContentAsync(
        IReadOnlyList<IBrowserFile> files,
        string fieldName)
    {
        var content = new MultipartFormDataContent();

        foreach (var file in files)
        {
            var ms = new MemoryStream();
            await using var readStream = file.OpenReadStream(FinancialDomainConstants.MaxUploadFileSizeBytes);
            await readStream.CopyToAsync(ms);
            ms.Position = 0;

            // StreamContent assume o descarte de 'ms' quando o MultipartFormDataContent é descartado
            content.Add(new StreamContent(ms), fieldName, file.Name);
        }

        return content;
    }
}
