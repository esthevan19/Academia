using MapsterMapper;
using GymManagementBLL.Services.Interfaces;
using GymManagementBLL.ViewModels.PlanViewModels;
using GymManagementDAL.Entities;
using GymManagementDAL.Repositories.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GymManagementBLL.Services.Classes
{
    public class PlanService : IPlanService
    {

        #region Fields

        private readonly IUnitOfWork _unitOfWork;
        private readonly IMapper _mapper;

        #endregion

        #region Constructor

        public PlanService(IUnitOfWork unitOfWork, IMapper mapper)
        {
            _unitOfWork = unitOfWork;
            _mapper = mapper;
        }

        #endregion

        #region GetAllPlans

        public bool CreatePlan(CreatePlanViewModel newPlan)
        {
            if (newPlan is null ||
                string.IsNullOrWhiteSpace(newPlan.PlanName) ||
                string.IsNullOrWhiteSpace(newPlan.Description) ||
                newPlan.DurationDays < 1 || newPlan.DurationDays > 365 ||
                newPlan.Price <= 0 || newPlan.Price > 10000)
                return false;

            try
            {
                var plan = new Plan
                {
                    Name = newPlan.PlanName.Trim(),
                    Description = newPlan.Description.Trim(),
                    DurationDays = newPlan.DurationDays,
                    Price = newPlan.Price,
                    IsActive = true,
                    Memberships = new HashSet<Membership>()
                };

                _unitOfWork.GetRepository<Plan>().Add(plan);
                return _unitOfWork.SaveChanges() > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public IEnumerable<PlanViewModel> GetAllPlans()
        {
            var plans = _unitOfWork.GetRepository<Plan>().GetAll();

            if (plans == null || !plans.Any()) return [];

            return _mapper.Map<IEnumerable<PlanViewModel>>(plans);

        }

        #endregion

        #region GetPlanDetails

        public PlanViewModel? GetPlanDetails(int planId)
        {
            var plan = _unitOfWork.GetRepository<Plan>().GetById(planId);

            if (plan is null) return null;

            return _mapper.Map<PlanViewModel>(plan);

        }

        #endregion

        #region UpdatePLan

        public UpdatePlanViewModel? GetPlanToUpdate(int planId)
        {
            var plan = _unitOfWork.GetRepository<Plan>().GetById(planId);
            // Sem snapshots em Membership, bloquear alterações retroativas após a primeira matrícula.
            if (plan == null || HasAnyMemberships(planId))
                return null;

            return _mapper.Map<UpdatePlanViewModel>(plan);
        }

        public bool UpdatePlan(int planId, UpdatePlanViewModel updatedPlan)
        {

            try
            {

                var planRepo = _unitOfWork.GetRepository<Plan>();
                var existingPlan = planRepo.GetById(planId);
                // Sem snapshots em Membership, preservar os termos vendidos em matrículas antigas.
                if (existingPlan is null || HasAnyMemberships(planId)) return false;

                _mapper.Map(updatedPlan, existingPlan);

                planRepo.Update(existingPlan);

                return _unitOfWork.SaveChanges() > 0;
            }
            catch (Exception)
            {
                return false;
            }

        }

        #endregion

        #region DeletePlan

        // Remove somente planos sem qualquer histórico de matrícula.
        // Não apagar matrículas antigas: elas fazem parte do histórico financeiro do aluno.
        public bool DeletePlan(int planId)
        {
            if (planId <= 0) return false;

            try
            {
                var planRepo = _unitOfWork.GetRepository<Plan>();
                var plan = planRepo.GetById(planId);

                if (plan == null || HasAnyMemberships(planId))
                    return false;

                planRepo.Delete(plan);
                return _unitOfWork.SaveChanges() > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        #endregion

        #region PlanStatus

        public bool PlanStatusToggle(int planId)
        {

            try
            {

                var planRepo = _unitOfWork.GetRepository<Plan>();
                var plan = planRepo.GetById(planId);
                if (plan == null || HasActivateMemberships(planId)) return false;

                plan.IsActive = !plan.IsActive;

                planRepo.Update(plan);

                return _unitOfWork.SaveChanges() > 0;

            }
            catch (Exception)
            {
                return false;
            }

        }

        #endregion

        #region Helper Method

        private bool HasActivateMemberships(int planId)
        {
            return _unitOfWork.GetRepository<Membership>()
                .GetAll(mp => mp.PlanId == planId && mp.EndDate >= BrazilClock.Now).Any();
        }

        private bool HasAnyMemberships(int planId)
        {
            return _unitOfWork.GetRepository<Membership>()
                .GetAll(mp => mp.PlanId == planId).Any();
        }

        #endregion

    }
}
