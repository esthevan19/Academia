using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GymManagementBLL.ViewModels.AdminManamentViewModels
{
    public class CreateAdminViewModel
    {
        [Required(ErrorMessage = "Informe o e-mail.")]
        [EmailAddress(ErrorMessage = "Informe um e-mail válido.")]
        [Display(Name = "E-mail")]
        
        public string Email { get; set; } = null!;

        [Required(ErrorMessage = "Informe o nome de usuário.")]
        [StringLength(50, MinimumLength = 3, ErrorMessage = "O nome de usuário deve ter entre 3 e 50 caracteres.")]
        [Display(Name = "Nome de usuário")]
        
        public string UserName { get; set; } = null!;

        [Required(ErrorMessage = "Informe o primeiro nome.")]
        [StringLength(50, MinimumLength = 1, ErrorMessage = "O nome deve ter no máximo 50 caracteres.")]
        [Display(Name = "Nome")]
        
        public string FirstName { get; set; } = null!;

        [Required(ErrorMessage = "Informe o sobrenome.")]
        [StringLength(50, MinimumLength = 1, ErrorMessage = "O sobrenome deve ter no máximo 50 caracteres.")]
        [Display(Name = "Sobrenome")]
        
        public string LastName { get; set; } = null!;

        [Phone(ErrorMessage = "Informe um telefone válido.")]
        [Display(Name = "Celular com DDD")]
        
        public string? PhoneNumber { get; set; }

        [Required(ErrorMessage = "Informe a senha.")]
        [MinLength(12, ErrorMessage = "A senha precisa ter pelo menos 12 caracteres.")]
        [DataType(DataType.Password)]
        [Display(Name = "Senha")]
        
        public string Password { get; set; } = null!;

        [Required(ErrorMessage = "Confirme a senha.")]
        [DataType(DataType.Password)]
        [Compare("Password", ErrorMessage = "As senhas não coincidem.")]
        [Display(Name = "Confirmar senha")]
        
        public string ConfirmPassword { get; set; } = null!;

        [Required(ErrorMessage = "O Perfil/Função é obrigatório")]
        [Display(Name = "Perfil / Função")]
        public string Role { get; set; } = "Admin";
    }
}
