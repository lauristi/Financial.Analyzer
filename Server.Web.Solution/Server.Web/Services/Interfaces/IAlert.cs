using Core.HttpHandleResults.Responses;

namespace Server.Web.Services.Interfaces
{
    public interface IAlertService
    {
        string Title { get; }
        string Message { get; }
        string? TraceId { get; }
        string CssClass { get; }
        bool IsVisible { get; }
        bool IsLoading { get; }

        event Action? OnChange;

        Task Show<T>(GenericResponseEnvelope<T> result, string css);
        Task Show(string message, string css, string? title = null, int durationMs = 4500);
        void ShowLoading(string message);
        void Hide();
    }
}
