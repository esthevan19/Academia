namespace GymManagementDAL.Entities;

/// <summary>Auditoria de cada tentativa de entrada física na academia.</summary>
public sealed class GymAccessLog : BaseEntity
{
    public int? MemberId { get; set; }
    public Member? Member { get; set; }
    public string? StaffUserId { get; set; }
    public bool AccessGranted { get; set; }
    public string ResultMessage { get; set; } = null!;
    public string? TokenHash { get; set; }
}
