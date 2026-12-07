namespace GymManagementDAL.Entities;

/// <summary>Credencial temporária de entrada, de uso único.</summary>
public sealed class GymAccessToken : BaseEntity
{
    public int MemberId { get; set; }
    public Member Member { get; set; } = null!;
    public string TokenHash { get; set; } = null!;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? UsedAtUtc { get; set; }
    public string? UsedByUserId { get; set; }
    public bool? AccessGranted { get; set; }
    public string? ResultMessage { get; set; }
}
