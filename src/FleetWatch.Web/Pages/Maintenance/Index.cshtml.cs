using System.Net;
using System.Security.Claims;
using FleetWatch.Core.Monitoring;
using FleetWatch.Web.Configuration;
using FleetWatch.Web.Maintenance;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FleetWatch.Web.Pages.Maintenance;

[Authorize(Policy = "MaintenanceOperator")]
public sealed class IndexModel(MaintenanceService service, RestartAudit audit, FleetWatchSettings settings) : PageModel
{
    public RestartMode? Mode => service.Mode;
    public IReadOnlyList<InventoryDevice> Targets { get; private set; } = [];
    public IReadOnlyList<RestartOperation> Operations { get; private set; } = [];
    public IReadOnlyList<RestartAuditEvent> SelectedHistory { get; private set; } = [];
    public RestartPreview? Preview { get; private set; }
    public bool PreviewUnavailable { get; private set; }

    [TempData]
    public string? Feedback { get; set; }

    private string? OperatorId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.Identity?.Name;

    private bool HasSecureTransport => settings.DemoMode || Request.IsHttps ||
        HttpContext.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address);

    public IActionResult OnGet(string? targetId, Guid? history)
    {
        if (!HasSecureTransport)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        Targets = service.Targets;
        Operations = audit.ReadRecent();
        if (history is Guid requestId && Operations.Any(operation => operation.Id == requestId))
        {
            SelectedHistory = audit.ReadEvents(requestId);
        }

        if (targetId is not null)
        {
            Preview = service.Preview(targetId, OperatorId);
            PreviewUnavailable = Preview is null;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? token, string? confirmedName)
    {
        if (!HasSecureTransport)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var result = await service.RequestAsync(token, confirmedName, OperatorId);
        Feedback = result.ToString();
        return RedirectToPage();
    }
}
