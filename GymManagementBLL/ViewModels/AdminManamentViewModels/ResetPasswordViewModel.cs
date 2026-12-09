using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GymManagementBLL.ViewModels.AdminManamentViewModels
{
    public class ResetPasswordViewModel
    {
        [Required]
        public string Id { get; set; } = null!;
         
        [Required(ErrorMessage = "Informe a nova senha.")]
        [MinLength(12, ErrorMessage = "A senha precisa ter pelo menos 12 caracteres.")]
        [DataType(DataType.Password)]
        [Display(Name = "Nova senha")]
        public string NewPassword { get; set; } = null!;

        [Required(ErrorMessage = "Confirme a nova senha.")]
        [DataType(DataType.Password)]
        [Compare("NewPassword", ErrorMessage = "As senhas não coincidem.")]
        [Display(Name = "Confirmar senha")]
        public string ConfirmPassword { get; set; } = null!;
    }
}
