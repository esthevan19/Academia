using System;
using System.IO;

namespace GymManagementPL.Security;

/// <summary>
/// Garante que o key ring de Data Protection fique fora das pastas publicadas.
/// </summary>
public static class DataProtectionKeyPathValidator
{
    public static void EnsureOutsideRoots(string keyDirectory, params string?[] protectedRoots)
    {
        if (string.IsNullOrWhiteSpace(keyDirectory) || !Path.IsPathFullyQualified(keyDirectory))
            throw new InvalidOperationException("O diretório de Data Protection deve ser absoluto.");

        var fullKeyPath = Path.GetFullPath(keyDirectory);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        foreach (var protectedRoot in protectedRoots)
        {
            if (string.IsNullOrWhiteSpace(protectedRoot))
                continue;

            var fullRoot = Path.GetFullPath(protectedRoot);
            var rootPrefix = fullRoot.EndsWith(Path.DirectorySeparatorChar)
                ? fullRoot
                : fullRoot + Path.DirectorySeparatorChar;

            if (string.Equals(fullKeyPath, fullRoot, comparison) ||
                fullKeyPath.StartsWith(rootPrefix, comparison))
                throw new InvalidOperationException(
                    "O diretório de Data Protection precisa ficar fora de wwwroot e ContentRootPath.");
        }
    }
}
