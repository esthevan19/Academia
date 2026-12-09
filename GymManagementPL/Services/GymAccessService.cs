using System.Security.Cryptography;
using System.Text;
using GymManagementDAL.Data.Contexts;
using GymManagementBLL.Services.Classes;
using GymManagementDAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace GymManagementPL.Services;

/// <summary>Emite QR temporário e valida entrada única pela recepção.</summary>
public sealed class GymAccessService
{
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromSeconds(90);
    private readonly GymDbContext _db;

    public GymAccessService(GymDbContext db) => _db = db;

    public sealed record IssueResult(bool Success, string Message, string? Token = null, int ExpiresInSeconds = 0);
    public sealed record ValidateResult(bool Success, string Message, string? MemberName = null);
    public sealed record AccessLogItem(int Id, string? MemberName, string? StaffName, bool AccessGranted, string ResultMessage, DateTime CreatedAt);

    public async Task<IReadOnlyList<AccessLogItem>> RecentLogsAsync(CancellationToken ct = default) =>
        await _db.GymAccessLogs.AsNoTracking()
            .Include(x => x.Member)
            .OrderByDescending(x => x.CreatedAt)
            .Take(50)
            .Select(x => new AccessLogItem(x.Id, x.Member == null ? null : x.Member.Name,
                _db.Users.Where(user => user.Id == x.StaffUserId).Select(user => user.Email).FirstOrDefault(),
                x.AccessGranted, x.ResultMessage, x.CreatedAt))
            .ToListAsync(ct);

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public async Task<IssueResult> IssueAsync(int memberId, CancellationToken ct = default)
    {
        if (memberId <= 0)
            return new(false, "Cadastro de aluno inválido.");

        // A emissão, invalidação dos QR anteriores e criação do novo token são
        // uma única transação serializável. Duas requisições simultâneas não
        // conseguem deixar dois QR Codes ativos para o mesmo aluno.
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable, ct);

            var nowUtc = DateTime.UtcNow;
            var nowLocal = BrazilClock.Now;
            var active = await _db.Memberships.AsNoTracking().AnyAsync(
                x => x.MemberId == memberId && x.CreatedAt <= nowLocal && x.EndDate >= nowLocal, ct);
            if (!active)
            {
                await transaction.RollbackAsync(ct);
                return new IssueResult(false, "Sua matrícula não está vigente. Procure a recepção.");
            }

            var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');

            await _db.GymAccessTokens
                .Where(x => x.MemberId == memberId && x.UsedAtUtc == null && x.ExpiresAtUtc >= nowUtc)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.UsedAtUtc, nowUtc)
                    .SetProperty(x => x.AccessGranted, false)
                    .SetProperty(x => x.ResultMessage, "QR substituído por uma nova emissão."), ct);

            _db.GymAccessTokens.Add(new GymAccessToken
            {
                MemberId = memberId,
                TokenHash = Hash(token),
                CreatedAt = nowLocal,
                ExpiresAtUtc = nowUtc.Add(TokenLifetime)
            });
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return new IssueResult(true, "Apresente este QR Code à recepção.",
                token, (int)TokenLifetime.TotalSeconds);
        });
    }

    public async Task<ValidateResult> ValidateAsync(string? token, string staffUserId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 100 ||
            token.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
            return await RecordDeniedAsync(null, null, staffUserId, "QR Code inválido.", ct);

        var hash = Hash(token);
        var now = DateTime.UtcNow;
        var nowLocal = BrazilClock.Now;
        var credential = await _db.GymAccessTokens
            .AsNoTracking()
            .Include(x => x.Member)
            .SingleOrDefaultAsync(x => x.TokenHash == hash, ct);

        if (credential is null)
            return await RecordDeniedAsync(null, hash, staffUserId, "QR Code não reconhecido.", ct);

        if (credential.UsedAtUtc is not null)
            return await RecordDeniedAsync(credential.MemberId, hash, staffUserId, "Este QR Code já foi utilizado.", ct);

        if (credential.ExpiresAtUtc < now)
        {
            return await ConsumeAndRecordDeniedAsync(credential.Id, credential.MemberId, hash, staffUserId,
                now, "QR Code expirado. Peça ao aluno para gerar outro.", ct);
        }

        // A estratégia de retry do SQL Server deve executar a transação como uma unidade.
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable, ct);

            // Revalida a matrícula dentro da mesma transação que consome o QR.
            var membershipActive = await _db.Memberships.AsNoTracking().AnyAsync(
                x => x.MemberId == credential.MemberId && x.CreatedAt <= nowLocal && x.EndDate >= nowLocal, ct);
            if (!membershipActive)
            {
                await _db.GymAccessTokens
                    .Where(x => x.Id == credential.Id && x.UsedAtUtc == null)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.UsedAtUtc, now)
                        .SetProperty(x => x.UsedByUserId, staffUserId)
                        .SetProperty(x => x.AccessGranted, false)
                        .SetProperty(x => x.ResultMessage, "Matrícula não vigente. Entrada não autorizada."), ct);
                _db.GymAccessLogs.Add(new GymAccessLog
                {
                    MemberId = credential.MemberId,
                    StaffUserId = staffUserId,
                    AccessGranted = false,
                    ResultMessage = "Matrícula não vigente. Entrada não autorizada.",
                    TokenHash = hash,
                    CreatedAt = nowLocal
                });
                await _db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return new ValidateResult(false, "Matrícula não vigente. Entrada não autorizada.");
            }

            var consumed = await _db.GymAccessTokens
                .Where(x => x.Id == credential.Id && x.UsedAtUtc == null && x.ExpiresAtUtc >= now)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.UsedAtUtc, now)
                    .SetProperty(x => x.UsedByUserId, staffUserId)
                    .SetProperty(x => x.AccessGranted, true)
                    .SetProperty(x => x.ResultMessage, "Entrada autorizada."), ct);

            if (consumed != 1)
            {
                await transaction.RollbackAsync(ct);
                return await RecordDeniedAsync(credential.MemberId, hash, staffUserId,
                    "QR Code expirado ou já utilizado.", ct);
            }

            await _db.GymAccessLogs.AddAsync(new GymAccessLog
            {
                MemberId = credential.MemberId,
                StaffUserId = staffUserId,
                AccessGranted = true,
                ResultMessage = "Entrada autorizada.",
                TokenHash = hash,
                CreatedAt = nowLocal
            }, ct);
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new ValidateResult(true, "Entrada autorizada.", credential.Member.Name);
        });
    }

    private async Task<ValidateResult> ConsumeAndRecordDeniedAsync(
        int tokenId, int memberId, string hash, string staffUserId, DateTime now, string message, CancellationToken ct)
    {
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(ct);
            await _db.GymAccessTokens.Where(x => x.Id == tokenId && x.UsedAtUtc == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.UsedAtUtc, now)
                    .SetProperty(x => x.UsedByUserId, staffUserId)
                    .SetProperty(x => x.AccessGranted, false)
                    .SetProperty(x => x.ResultMessage, message), ct);
            _db.GymAccessLogs.Add(new GymAccessLog
            {
                MemberId = memberId,
                StaffUserId = staffUserId,
                AccessGranted = false,
                ResultMessage = message,
                TokenHash = hash,
                CreatedAt = BrazilClock.Now
            });
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new ValidateResult(false, message);
        });
    }

    private async Task<ValidateResult> RecordDeniedAsync(int? memberId, string? hash, string staffUserId, string message, CancellationToken ct)
    {
        _db.GymAccessLogs.Add(new GymAccessLog
        {
            MemberId = memberId,
            StaffUserId = staffUserId,
            AccessGranted = false,
            ResultMessage = message,
            TokenHash = hash,
            CreatedAt = BrazilClock.Now
        });
        await _db.SaveChangesAsync(ct);
        return new(false, message);
    }
}
