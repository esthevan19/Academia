namespace GymManagementBLL.Services.Classes;

/// <summary>
/// Compatibilidade para os serviços BLL; a implementação compartilhada fica na camada DAL
/// para que entidades e serviços usem exatamente o mesmo horário civil brasileiro.
/// </summary>
public static class BrazilClock
{
    public static DateTime Now => GymManagementDAL.Utilities.BrazilClock.Now;
}
