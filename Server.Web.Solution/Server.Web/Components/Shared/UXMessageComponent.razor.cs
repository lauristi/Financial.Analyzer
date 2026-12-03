using Microsoft.AspNetCore.Components;
using Server.Web.Services.Interfaces;

namespace Server.Web.Components.Shared;

public partial class UXMessageComponent : ComponentBase, IDisposable
{
    [Inject]
    protected IAlertService AlertService { get; set; } = default!;

    protected override void OnInitialized()
    {
        AlertService.OnChange += HandleStateChanged;
    }

    private void HandleStateChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        AlertService.OnChange -= HandleStateChanged;
    }
}
