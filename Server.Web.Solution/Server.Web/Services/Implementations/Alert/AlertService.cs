using Core.HttpHandleResults.Responses;
using Server.Web.Services.Interfaces;

/// <summary>
/// Serviço Observer de notificações Toast.
/// Cancela automaticamente temporizadores anteriores para evitar que uma notificação antiga feche a atual.
/// </summary>
public class AlertService : IAlertService, IDisposable
{
    private CancellationTokenSource? _dismissCts;

    public string Title { get; private set; } = string.Empty;
    public string Message { get; private set; } = string.Empty;
    public string? TraceId { get; private set; }
    public string CssClass { get; private set; } = "toast-info";
    public bool IsVisible { get; private set; }
    public bool IsLoading { get; private set; }

    public event Action? OnChange;

    public async Task Show<T>(GenericResponseEnvelope<T> result, string css)
    {
        var details = result.ErrorDetails;
        var errorItems = details?.Errors?.Any() == true
            ? details.Errors
            : result.Errors?.ToList();

        string resolvedTitle = !string.IsNullOrWhiteSpace(details?.Title)
            ? details.Title
            : (result.IsSuccess ? "Operação concluída" : "Atenção");

        string resolvedMessage;
        if (errorItems != null && errorItems.Count > 0)
        {
            resolvedMessage = string.Join(" • ", errorItems);
        }
        else if (!string.IsNullOrWhiteSpace(result.Message))
        {
            resolvedMessage = result.Message;
        }
        else
        {
            resolvedMessage = result.IsSuccess ? "Operação realizada com sucesso!" : "Ocorreu um erro desconhecido.";
        }

        TraceId = string.IsNullOrWhiteSpace(details?.TraceId) ? null : details.TraceId;
        await ShowInternalAsync(resolvedMessage, css, resolvedTitle, durationMs: result.IsSuccess ? 4000 : 6500);
    }

    public async Task Show(string message, string css, string? title = null, int durationMs = 4500)
    {
        TraceId = null;
        await ShowInternalAsync(message, css, title ?? ResolveDefaultTitle(css), durationMs);
    }

    public void ShowLoading(string message)
    {
        CancelPendingDismiss();

        Title = "Processando";
        Message = message;
        TraceId = null;
        CssClass = "toast-info";
        IsLoading = true;
        IsVisible = true;
        NotifyStateChanged();
    }

    public void Hide()
    {
        CancelPendingDismiss();
        IsLoading = false;
        IsVisible = false;
        NotifyStateChanged();
    }

    private async Task ShowInternalAsync(string message, string css, string title, int durationMs)
    {
        CancelPendingDismiss();
        _dismissCts = new CancellationTokenSource();
        var token = _dismissCts.Token;

        Title = title;
        Message = message;
        CssClass = MapCssClass(css);
        IsLoading = false;
        IsVisible = true;
        NotifyStateChanged();

        try
        {
            await Task.Delay(durationMs, token);
            IsVisible = false;
            NotifyStateChanged();
        }
        catch (TaskCanceledException)
        {
            // Nova notificação substituiu a anterior; não fecha o toast atual
        }
    }

    private void CancelPendingDismiss()
    {
        if (_dismissCts != null)
        {
            _dismissCts.Cancel();
            _dismissCts.Dispose();
            _dismissCts = null;
        }
    }

    private static string MapCssClass(string css) => css switch
    {
        "alert-success" or "toast-success" => "toast-success",
        "alert-danger" or "toast-danger" => "toast-danger",
        "alert-warning" or "toast-warning" => "toast-warning",
        _ => "toast-info"
    };

    private static string ResolveDefaultTitle(string css) => MapCssClass(css) switch
    {
        "toast-success" => "Sucesso",
        "toast-danger" => "Erro",
        "toast-warning" => "Aviso",
        _ => "Informação"
    };

    private void NotifyStateChanged() => OnChange?.Invoke();

    public void Dispose() => CancelPendingDismiss();
}
