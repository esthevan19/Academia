using System.Security.Claims;
using GymManagementPL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GymManagementPL.Controllers;

[Authorize(Roles = "SuperAdmin,Admin,Gerente,Recepcionista")]
public sealed class AccessCheckInController : Controller
{
    private readonly GymAccessService _access;
    public AccessCheckInController(GymAccessService access) => _access = access;

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(await _access.RecentLogsAsync(ct));

    public sealed class ScanInput { public string? Token { get; set; } }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm([FromForm] ScanInput input, CancellationToken ct)
    {
        var staffId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(staffId)) return Unauthorized();
        var token = input.Token?.StartsWith("GYMFLOW-ACCESS:", StringComparison.Ordinal)
            == true ? input.Token["GYMFLOW-ACCESS:".Length..] : input.Token;
        var result = await _access.ValidateAsync(token, staffId, ct);
        TempData[result.Success ? "SuccessMessage" : "ErrorMessage"] =
            result.Success ? result.MemberName + " — " + result.Message : result.Message;
        return RedirectToAction(nameof(Index));
    }
}
