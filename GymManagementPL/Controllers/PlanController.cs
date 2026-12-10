using GymManagementBLL.Services.Interfaces;
using GymManagementBLL.ViewModels.PlanViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GymManagementPL.Controllers
{
    [Authorize]
    public class PlanController : Controller
    {

        private readonly IPlanService _planService;

        public PlanController(IPlanService planService)
        {
            _planService = planService;
        }

        public IActionResult Index()
        {
            var plans = _planService.GetAllPlans();
            return View(plans);
        }

        public IActionResult Details(int id)
        {
            if (id <= 0)
            {
                TempData["ErrorMessage"] = "Identificador do plano inválido.";
                return RedirectToAction(nameof(Index));
            }

            var plan = _planService.GetPlanDetails(id);

            if (plan == null)
            {
                TempData["ErrorMessage"] = $"Plano não encontrado: {id}";
                return RedirectToAction(nameof(Index));
            }

            return View(plan);

        }


        [HttpGet]
        [Authorize(Roles = "SuperAdmin,Admin,Gerente")]
        public IActionResult Create() => View(new CreatePlanViewModel());

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "SuperAdmin,Admin,Gerente")]
        public IActionResult Create(CreatePlanViewModel model)
        {
            if (!ModelState.IsValid) return View(model);
            if (!_planService.CreatePlan(model))
            {
                ModelState.AddModelError(string.Empty, "Não foi possível salvar o plano. Confira os dados.");
                return View(model);
            }
            TempData["SuccessMessage"] = "Plano cadastrado com sucesso.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Roles = "SuperAdmin,Admin,Gerente")]
        public IActionResult Edit(int id)
        {
            if (id <= 0)
            {
                TempData["ErrorMessage"] = "Identificador do plano inválido.";
                return RedirectToAction(nameof(Index));
            }

            var plan = _planService.GetPlanToUpdate(id);

            if (plan == null)
            {
                TempData["ErrorMessage"] = "O plano não existe ou já possui histórico de matrículas. Para preservar os termos vendidos, crie um novo plano em vez de alterar este.";
                return RedirectToAction(nameof(Index));
            }

            return View(plan);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "SuperAdmin,Admin,Gerente")]
        public IActionResult Edit(int id, UpdatePlanViewModel updatedPlan)
        {
            if (id <= 0)
            {
                TempData["ErrorMessage"] = "Identificador do plano inválido.";
                return RedirectToAction(nameof(Index));
            }

            if (!ModelState.IsValid)
            {
                ModelState.AddModelError("WrongData", "Confira as informações do plano.");
                return View(updatedPlan);
            }

            var result = _planService.UpdatePlan(id, updatedPlan);

            if (result)
                TempData["SuccessMessage"] = "Plano atualizado com sucesso!";
            else
                TempData["ErrorMessage"] = "Este plano já possui histórico de matrículas e não pode ter nome, preço ou duração alterados. Cadastre um novo plano para preservar o histórico.";

            return RedirectToAction(nameof(Index));

        }

        // Exclusão física somente quando não existe nenhuma matrícula vinculada.
        // O serviço também valida essa regra para impedir exclusões por chamadas diretas.
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "SuperAdmin,Admin,Gerente")]
        public IActionResult Delete(int id)
        {
            if (id <= 0)
            {
                TempData["ErrorMessage"] = "Identificador do plano inválido.";
                return RedirectToAction(nameof(Index));
            }

            var result = _planService.DeletePlan(id);

            TempData[result ? "SuccessMessage" : "ErrorMessage"] = result
                ? "Plano excluído com sucesso."
                : "Não foi possível excluir o plano. Ele pode não existir ou possuir matrículas vinculadas. Preserve o histórico dos alunos e desative o plano, se necessário.";

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "SuperAdmin,Admin,Gerente")]
        public IActionResult Activate(int id)
        {

            if (id <= 0)
            {
                TempData["ErrorMessage"] = "Identificador do plano inválido.";
                return RedirectToAction(nameof(Index));
            }

            var result = _planService.PlanStatusToggle(id);

            if (result)
                TempData["SuccessMessage"] = "Situação do plano atualizada com sucesso!";
            else
                TempData["ErrorMessage"] = "Não foi possível alterar a situação do plano.";

            return RedirectToAction(nameof(Index));

        }
    }
}
