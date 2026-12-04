using System.ComponentModel.DataAnnotations;
namespace GymManagementBLL.ViewModels.SessionViewModels
{
    public class CreateSessionViewModel
    {
        [Required(ErrorMessage = "A descrição é obrigatória.")]
        [StringLength(500, MinimumLength = 10, ErrorMessage = "A descrição deve ter entre 10 e 500 caracteres.")]
        [Display(Name = "Descrição")]
        public string Description { get; set; } = null!;

        [Range(1, 25, ErrorMessage = "A capacidade deve ser de 1 a 25 participantes.")]
        [Display(Name = "Capacidade")]
        public int Capacity { get; set; }

        [Required(ErrorMessage = "Informe a data e o horário de início.")]
        [Display(Name = "Data e Horário de Início")]
        public DateTime StartDate { get; set; }

        [Required(ErrorMessage = "Informe a data e o horário de término.")]
        [Display(Name = "Data e Horário de Término")]
        public DateTime EndDate { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Selecione um professor responsável válido.")]
        [Display(Name = "Professor responsável")]
        public int TrainerId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Selecione um tipo de aula válido.")]
        [Display(Name = "Tipo de aula")]
        public int CategoryId { get; set; }
    }
}
