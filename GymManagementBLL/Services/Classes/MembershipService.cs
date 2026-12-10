using MapsterMapper;
using GymManagementDAL.Data.Contexts;
using Microsoft.EntityFrameworkCore;
using System.Data;
using GymManagementBLL.Services.Interfaces;
using GymManagementBLL.ViewModels.MembershipViewModels;
using GymManagementDAL.Entities;
using GymManagementDAL.Repositories.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GymManagementBLL.Services.Classes
{
    public class MembershipService : IMembershipService
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly IMapper _mapper;
        private readonly GymDbContext _db;

        public MembershipService(IUnitOfWork unitOfWork, IMapper mapper, GymDbContext db)
        {
            _unitOfWork = unitOfWork;
            _mapper = mapper;
            _db = db;
        }

        public IEnumerable<MembershipViewModel> GetAllMemberships()
        {

            var memberships = _unitOfWork.MembershipRepository.GetAllMembershipsWithMemberAndPLan(x => true)
                .OrderByDescending(x => x.EndDate).ToList();
            if (!memberships.Any()) return [];
            return _mapper.Map<IEnumerable<MembershipViewModel>>(memberships);
        }

        public bool CreateMembership(CreateMembershipViewModel createdMembership)
        {
            if (createdMembership is null || createdMembership.MemberId <= 0 || createdMembership.PlanId <= 0)
                return false;

            try
            {
                // Impede duas requisições simultâneas de criarem matrículas conflitantes.
                using var transaction = _db.Database.BeginTransaction(IsolationLevel.Serializable);
                var now = BrazilClock.Now;
                var startDate = createdMembership.StartDate ?? now;
                var plan = _db.Plans.AsNoTracking()
                    .SingleOrDefault(x => x.Id == createdMembership.PlanId && x.IsActive);
                if (plan is null || plan.DurationDays <= 0 ||
                    !_db.Members.Any(x => x.Id == createdMembership.MemberId))
                    return false;

                var endDate = startDate.AddDays(plan.DurationDays);
                if (_db.Memberships.Any(x => x.MemberId == createdMembership.MemberId &&
                                             (x.EndDate >= now ||
                                              (x.CreatedAt < endDate && startDate < x.EndDate))))
                    return false;

                var membership = _mapper.Map<Membership>(createdMembership);
                membership.CreatedAt = startDate;
                membership.EndDate = endDate;
                _db.Memberships.Add(membership);

                if (_db.SaveChanges() <= 0) return false;
                transaction.Commit();
                return true;
            }
            catch
            {
                // Em falha ou conflito concorrente, a transação é revertida.
                return false;
            }
        }

        public bool DeleteMembership(int id)
        {
            try
            {
                // Cancelar encerra a vigência sem apagar o histórico financeiro do aluno.
                // Serializable evita que duas requisições cancelem a mesma matrícula em paralelo.
                using var transaction = _db.Database.BeginTransaction(IsolationLevel.Serializable);
                var now = BrazilClock.Now;
                var membership = _db.Memberships
                    .Where(x => x.MemberId == id && x.EndDate >= now)
                    .OrderByDescending(x => x.EndDate)
                    .FirstOrDefault();
                if (membership is null) return false;

                membership.EndDate = now.AddTicks(-1);
                membership.UpdatedAt = DateTime.UtcNow;
                if (_db.SaveChanges() <= 0) return false;
                transaction.Commit();
                return true;
            }
            catch
            {
                return false;
            }
        }

        public IEnumerable<MemberSelectListViewModel> GetMembersForDropDown()
        {
            var members = _unitOfWork.GetRepository<Member>().GetAll();
            return _mapper.Map<IEnumerable<MemberSelectListViewModel>>(members);
        }

        public IEnumerable<PlanSelectListViewModel> GetPlansForDropDown()
        {
            var plans = _unitOfWork.GetRepository<Plan>().GetAll(x => x.IsActive == true);
            return _mapper.Map<IEnumerable<PlanSelectListViewModel>>(plans);
        }

    }
}
