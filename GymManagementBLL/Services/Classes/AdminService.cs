using MapsterMapper;
using GymManagementBLL.Services.Interfaces;
using GymManagementBLL.ViewModels.AdminManamentViewModels;
using GymManagementDAL.Entities;
using Microsoft.AspNetCore.Identity;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GymManagementBLL.Services.Classes
{
    public class AdminService : IAdminService
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly IMapper _mapper;

        public AdminService(UserManager<ApplicationUser> userManager,
                            RoleManager<IdentityRole> roleManager,
                            IMapper mapper)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _mapper = mapper;
        }

        // =========================
        // Get all Admins
        // =========================
        public IEnumerable<AdminListViewModel> GetAllAdmins()
        {
            var admins = _userManager.GetUsersInRoleAsync("Admin").Result;
            return _mapper.Map<IEnumerable<AdminListViewModel>>(admins);
        }

        public IEnumerable<AdminListViewModel> GetAllUsers()
        {
            // O painel web e o aplicativo devem listar todas as contas, não apenas Admin.
            var users = _userManager.Users.OrderBy(x => x.Email).ToList();
            var priority = new[] { "SuperAdmin", "Admin", "Gerente", "Recepcionista", "Instrutor", "Aluno" };
            return users.Select(user =>
            {
                var roles = _userManager.GetRolesAsync(user).GetAwaiter().GetResult();
                var claims = _userManager.GetClaimsAsync(user).GetAwaiter().GetResult();
                var memberValue = claims.FirstOrDefault(c => c.Type == "gymflow:member_id")?.Value;
                return new AdminListViewModel
                {
                    Id = user.Id,
                    Email = user.Email ?? "",
                    UserName = user.UserName ?? "",
                    Role = priority.FirstOrDefault(roles.Contains) ?? roles.FirstOrDefault() ?? "Sem perfil",
                    LinkedMemberId = int.TryParse(memberValue, out var memberId) ? memberId : null
                };
            }).ToList();
        }

        // =========================
        // Create Admin
        // =========================
        public IdentityResult CreateAdmin(CreateAdminViewModel model)
        {
            // Respeita a função escolhida, sem permitir valores inesperados.
            var allowedRoles = new[] { "SuperAdmin", "Admin", "Gerente", "Recepcionista", "Instrutor", "Aluno" };
            if (!allowedRoles.Contains(model.Role) || !_roleManager.RoleExistsAsync(model.Role).GetAwaiter().GetResult())
                return IdentityResult.Failed(new IdentityError { Description = "Selecione um perfil cadastrado no sistema." });

            var user = _mapper.Map<ApplicationUser>(model);
            var created = _userManager.CreateAsync(user, model.Password).GetAwaiter().GetResult();
            if (!created.Succeeded) return created;

            var assigned = _userManager.AddToRoleAsync(user, model.Role).GetAwaiter().GetResult();
            if (!assigned.Succeeded)
                _userManager.DeleteAsync(user).GetAwaiter().GetResult();

            return assigned;
        }



        // =========================
        // Edit Admin
        // =========================

        public EditAdminViewModel GetAdminForUpdate(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null!;

            var user = _userManager.FindByIdAsync(id).Result;

            if (user == null)
                return null!;

            return _mapper.Map<EditAdminViewModel>(user);
        }


        public IdentityResult EditAdmin(EditAdminViewModel model)
        {
            var user = _userManager.FindByIdAsync(model.Id).Result;
            if (user == null)
                return IdentityResult.Failed(new IdentityError { Description = "User not found" });

            _mapper.Map(model, user);

            return _userManager.UpdateAsync(user).Result;
        }

        // =========================
        // Delete Admin
        // =========================
        public IdentityResult DeleteAdmin(string id)
        {
            var user = _userManager.FindByIdAsync(id).Result;
            if (user == null)
                return IdentityResult.Failed(new IdentityError { Description = "Usuário não encontrado." });

            if (_userManager.IsInRoleAsync(user, "SuperAdmin").GetAwaiter().GetResult() &&
                _userManager.GetUsersInRoleAsync("SuperAdmin").GetAwaiter().GetResult().Count <= 1)
                return IdentityResult.Failed(new IdentityError
                {
                    Description = "O último SuperAdmin não pode ser excluído."
                });

            return _userManager.DeleteAsync(user).GetAwaiter().GetResult();
        }

        // =========================
        // Reset Password
        // =========================
        public IdentityResult ResetPassword(ResetPasswordViewModel model)
        {
            var user = _userManager.FindByIdAsync(model.Id).Result;
            if (user == null)
                return IdentityResult.Failed(new IdentityError { Description = "User not found" });

            var token = _userManager.GeneratePasswordResetTokenAsync(user).Result;
            return _userManager.ResetPasswordAsync(user, token, model.NewPassword).Result;
        }

        // =========================
        // Get Roles
        // =========================
        public ManageRolesViewModel? GetRoles(string userId)
        {
            var user = _userManager.FindByIdAsync(userId).Result;
            if (user == null) return null;

            var roles = _roleManager.Roles.Select(r => r.Name).Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name!).ToList();
            var userRoles = _userManager.GetRolesAsync(user).Result;

            var model = _mapper.Map<ManageRolesViewModel>(user);
            model.AllRoles = roles;
            model.UserRoles = userRoles.ToList();

            return model;
        }

        // =========================
        // Add Role
        // =========================
        public IdentityResult AddRole(string userId, string role)
        {
            var allowedRoles = new[] { "SuperAdmin", "Admin", "Gerente", "Recepcionista", "Instrutor", "Aluno" };
            if (string.IsNullOrWhiteSpace(role) || !allowedRoles.Contains(role) ||
                !_roleManager.RoleExistsAsync(role).GetAwaiter().GetResult())
                return IdentityResult.Failed(new IdentityError { Description = "Perfil inválido." });

            var user = _userManager.FindByIdAsync(userId).GetAwaiter().GetResult();
            if (user is null)
                return IdentityResult.Failed(new IdentityError { Description = "Usuário não encontrado." });

            return _userManager.AddToRoleAsync(user, role).GetAwaiter().GetResult();
        }

        // =========================
        // Remove Role
        // =========================
        public IdentityResult RemoveRole(string userId, string role)
        {
            var user = _userManager.FindByIdAsync(userId).Result;
            if (user == null)
                return IdentityResult.Failed(new IdentityError { Description = "Usuário não encontrado." });

            if (string.Equals(role, "SuperAdmin", StringComparison.OrdinalIgnoreCase) &&
                _userManager.IsInRoleAsync(user, "SuperAdmin").GetAwaiter().GetResult() &&
                _userManager.GetUsersInRoleAsync("SuperAdmin").GetAwaiter().GetResult().Count <= 1)
                return IdentityResult.Failed(new IdentityError
                {
                    Description = "O último SuperAdmin não pode perder seu perfil."
                });

            return _userManager.RemoveFromRoleAsync(user, role).GetAwaiter().GetResult();
        }

    }
}
