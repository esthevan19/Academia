using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace GymManagementDAL.Data.DataSeed
{
    /// <summary>
    /// Garante que os seis perfis necessários existam sem bloquear threads
    /// do processo durante a inicialização do aplicativo.
    /// </summary>
    public static class IdentityDbContextSeeding
    {
        public static async Task<bool> SeedRolesAsync(
            RoleManager<IdentityRole> roleManager,
            ILogger logger,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(roleManager);
            ArgumentNullException.ThrowIfNull(logger);

            var roles = new[] { "SuperAdmin", "Admin", "Gerente", "Recepcionista", "Instrutor", "Aluno" };

            try
            {
                foreach (var roleName in roles)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (await roleManager.RoleExistsAsync(roleName))
                        continue;

                    var result = await roleManager.CreateAsync(new IdentityRole(roleName));
                    if (result.Succeeded)
                        continue;

                    // Duas instâncias podem inicializar ao mesmo tempo. Se a outra
                    // instância criou o mesmo perfil, a operação já está concluída.
                    if (result.Errors.Any(error => error.Code == "DuplicateRole") &&
                        await roleManager.RoleExistsAsync(roleName))
                        continue;

                    var codes = string.Join(", ", result.Errors.Select(error => error.Code));
                    logger.LogError("Não foi possível criar o perfil {Role}. Códigos: {ErrorCodes}",
                        roleName, codes);
                    return false;
                }

                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // Nunca registrar strings de conexão, senhas ou dados de usuários.
                logger.LogError("Falha ao inicializar perfis do GymFlow. Tipo: {ExceptionType}",
                    exception.GetType().Name);
                return false;
            }
        }
    }
}
