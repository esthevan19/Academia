using System.Security.Claims;
using GymManagementDAL.Data.Contexts;
using GymManagementPL.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace GymManagementPL.Controllers.Api;

[ApiController]
[Route("api/access")]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public sealed class GymAccessApiController : ControllerBase
{
    private readonly GymAccessService _access;
    private readonly GymDbContext _db;
    public GymAccessApiController(GymAccessService access, GymDbContext db) { _access = access; _db = db; }

    [HttpPost("mine/qr")]
    [Authorize(Roles = "Aluno")]
    [EnableRateLimiting("access-qr")]
    public async Task<IActionResult> MyQr(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        Response.Headers.Pragma = "no-cache";
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var memberClaim = User.FindFirstValue("gymflow:member_id");
        if (string.IsNullOrWhiteSpace(userId) || !int.TryParse(memberClaim, out var memberId) || memberId <= 0 ||
            !await _db.UserClaims.AsNoTracking().AnyAsync(x => x.UserId == userId &&
                x.ClaimType == "gymflow:member_id" && x.ClaimValue == memberId.ToString(), ct))
            return Conflict(new { success = false, message = "Sua conta não está vinculada a um cadastro de aluno." });

        var result = await _access.IssueAsync(memberId, ct);
        if (!result.Success) return Conflict(new { success = false, message = result.Message });
        var png = PngByteQRCodeHelper.GetQRCode("GYMFLOW-ACCESS:" + result.Token, QRCodeGenerator.ECCLevel.Q, 8);
        return Ok(new { success = true, qrImage = "data:image/png;base64," + Convert.ToBase64String(png),
            expiresInSeconds = result.ExpiresInSeconds, message = result.Message });
    }
}
