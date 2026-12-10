using System;

namespace GymManagementDAL.Utilities;

/// <summary>Relógio civil da academia, independente do fuso do servidor.</summary>
public static class BrazilClock
{
    private static readonly TimeZoneInfo BrazilZone = ResolveBrazilZone();

    private static TimeZoneInfo ResolveBrazilZone()
    {
        foreach (var zoneId in new[] { "America/Sao_Paulo", "E. South America Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(zoneId); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }

        return TimeZoneInfo.CreateCustomTimeZone(
            "BrazilStandardFallback", TimeSpan.FromHours(-3),
            "Horário de Brasília", "Horário de Brasília");
    }

    public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, BrazilZone);
}
