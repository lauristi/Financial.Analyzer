using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Server.Web.Services.Interfaces;

namespace Server.Web.Components.Shared;

/// <summary>
/// Componente reutilizável de upload de arquivos que unifica os antigos
/// UploadStatementComponent, UploadExcelComponent e UploadExpenseComponent.
/// </summary>
public partial class FileUploadCard : ComponentBase
{
    [Inject]
    protected IAlertService AlertService { get; set; } = default!;

    [Parameter] public string StepBadge { get; set; } = string.Empty;
    [Parameter] public string BadgeClass { get; set; } = "fa-badge-primary";
    [Parameter, EditorRequired] public string Title { get; set; } = string.Empty;
    [Parameter] public string Description { get; set; } = string.Empty;
    [Parameter] public string Accept { get; set; } = ".csv";
    [Parameter] public bool AllowMultiple { get; set; } = false;
    [Parameter] public string ButtonLabel { get; set; } = "Enviar";
    [Parameter] public string LoadingMessage { get; set; } = "Processando arquivo... Por favor, aguarde.";
    [Parameter] public string? SecondaryActionLabel { get; set; }
    [Parameter] public EventCallback OnSecondaryAction { get; set; }
    [Parameter] public RenderFragment? ExtraOptions { get; set; }
    [Parameter, EditorRequired] public EventCallback<IReadOnlyList<IBrowserFile>> OnUpload { get; set; }

    protected IReadOnlyList<IBrowserFile> SelectedFiles { get; private set; } = Array.Empty<IBrowserFile>();
    protected bool IsLoading { get; private set; }

    protected bool HasFiles => SelectedFiles.Count > 0;
    protected bool CanUpload => HasFiles && !IsLoading;

    protected void HandleFileSelected(InputFileChangeEventArgs e)
    {
        SelectedFiles = AllowMultiple
            ? e.GetMultipleFiles(maximumFileCount: 15)
            : new[] { e.File };
    }

    protected async Task UploadAsync()
    {
        if (!CanUpload)
            return;

        try
        {
            IsLoading = true;
            AlertService.ShowLoading(LoadingMessage);

            await OnUpload.InvokeAsync(SelectedFiles);
        }
        catch (Exception ex)
        {
            await AlertService.Show($"Ocorreu um erro inesperado ao enviar os arquivos: {ex.Message}", "toast-danger");
        }
        finally
        {
            IsLoading = false;
        }
    }

    protected async Task InvokeSecondaryActionAsync()
    {
        if (IsLoading || !OnSecondaryAction.HasDelegate)
            return;

        try
        {
            IsLoading = true;
            await OnSecondaryAction.InvokeAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    protected static string FormatFileSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }
}
