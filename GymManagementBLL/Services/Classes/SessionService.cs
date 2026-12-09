using MapsterMapper;
using GymManagementBLL.Services.Interfaces;
using GymManagementBLL.ViewModels.SessionViewModels;
using GymManagementDAL.Entities;
using GymManagementDAL.Repositories.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static System.Collections.Specialized.BitVector32;

namespace GymManagementBLL.Services.Classes
{
    public class SessionService : ISessionService
    {

        #region Fields

        private readonly IUnitOfWork _unitOfWork;
        private readonly IMapper _mapper;

        #endregion

        #region Constructor

        public SessionService(IUnitOfWork unitOfWork, IMapper mapper)
        {
            this._unitOfWork = unitOfWork;
            this._mapper = mapper;
        }

        #endregion

        #region CreateSession

        public bool CreateSession(CreateSessionViewModel createdSession)
        {
            try
            {

                if (createdSession is null) return false;
                if (!IsTrainerExist(createdSession.TrainerId)) return false;
                if (!IsOfficialCategory(createdSession.CategoryId)) return false;
                if (!IsValidDateRange(createdSession.StartDate, createdSession.EndDate)) return false;
                if (_unitOfWork.SessionRepository.HasTrainerConflict(
                    createdSession.TrainerId, createdSession.StartDate, createdSession.EndDate)) return false;

                var mappedSession = _mapper.Map<Session>(createdSession);

                _unitOfWork.GetRepository<Session>().Add(mappedSession);
                mappedSession.CreatedAt = DateTime.UtcNow;
                return _unitOfWork.SaveChanges() > 0;

            }
            catch (Exception)
            {
                return false;
            }
        }

        #endregion

        #region GetALlSessions

        public IEnumerable<SessionViewModel> GetAllSessions()
        {
            var sessions = _unitOfWork.SessionRepository.GetAllSessionsWithTrainerAndCategory().OrderByDescending(x => x.StartDate);

            if (sessions == null || !sessions.Any()) return [];

            var mappedSessions = _mapper.Map<IEnumerable<Session>, IEnumerable<SessionViewModel>>(sessions);

            foreach (var session in mappedSessions)
                session.AvailableSlots = session.Capacity - _unitOfWork.SessionRepository.GetCountOfBooksSlots(session.Id);

            return mappedSessions;

        }

        #endregion

        #region GetSessionDetails

        public SessionViewModel? GetSessionDetails(int sessionId)
        {

            var sessoin = _unitOfWork.SessionRepository.GetSessionWithTrainerAndCategory(sessionId);

            if (sessoin == null) return null;

            var mappedSession = _mapper.Map<SessionViewModel>(sessoin);

            mappedSession.AvailableSlots = mappedSession.Capacity - _unitOfWork.SessionRepository.GetCountOfBooksSlots(sessionId);
            return mappedSession;

        }

        #endregion

        #region UpdateSession

        public UpdateSessionViewModel? GetSessionToUpdate(int sessionId)
        {
            var sessionRepo = _unitOfWork.GetRepository<Session>();
            var session = sessionRepo.GetById(sessionId);

            if (session is null || !IsSessionValidToUpdate(session)) return null;

            return _mapper.Map<UpdateSessionViewModel>(session);

        }

        public bool UpdateSession(int sessionId, UpdateSessionViewModel updateSession)
        {
            try
            {

                var sessionRepo = _unitOfWork.GetRepository<Session>();
                var session = sessionRepo.GetById(sessionId);

                if (updateSession is null || session is null) return false;
                if (!IsTrainerExist(updateSession.TrainerId)) return false;
                if (!IsValidDateRange(updateSession.StartDate, updateSession.EndDate)) return false;
                if (_unitOfWork.SessionRepository.HasTrainerConflict(
                    updateSession.TrainerId, updateSession.StartDate, updateSession.EndDate, sessionId)) return false;
                if (!IsSessionValidToUpdate(session)) return false;


                _mapper.Map(updateSession, session);
                session!.UpdatedAt = DateTime.UtcNow;

                sessionRepo.Update(session);

                return _unitOfWork.SaveChanges() > 0;

            }
            catch (Exception)
            {
                return false;
            }


        }

        #endregion

        #region RemoveSession

        public bool RemoveSession(int sessionId)
        {
            try
            {

                var sessionRepo = _unitOfWork.GetRepository<Session>();
                var session = sessionRepo.GetById(sessionId);

                if (session is null || !IsSessionValidToRemove(session)) return false;

                sessionRepo.Delete(session!);

                return _unitOfWork.SaveChanges() > 0;

            }
            catch (Exception)
            {
                return false;
            }
        }

        #endregion

        #region GetDataForDropDown 

        public IEnumerable<TrainerSelectViewModel> GetTrainersForDropDown()
        {
            var trainers = _unitOfWork.GetRepository<Trainer>().GetAll();

            return _mapper.Map<IEnumerable<TrainerSelectViewModel>>(trainers);
        }

        public IEnumerable<CategorySelectViewModel> GetCategoriesForDropDown()
        {
            // Novas aulas usam somente as modalidades oficiais em português.
            // Categorias antigas permanecem no banco para preservar aulas históricas.
            var categories = _unitOfWork.GetRepository<Category>()
                .GetAll(category => OfficialSessionCategories.Contains(category.CategoryName.Trim()));

            return _mapper.Map<IEnumerable<CategorySelectViewModel>>(
                categories.OrderBy(category => Array.IndexOf(OfficialSessionCategories, category.CategoryName.Trim())));
        }

        #endregion

        #region Helper Method

        private bool IsTrainerExist(int TrainerId)
        {
            return _unitOfWork.GetRepository<Trainer>().GetAll(x => x.Id == TrainerId).Any();
        }

        private static readonly string[] OfficialSessionCategories =
        {
            "Musculação",
            "Treinamento funcional",
            "Condicionamento físico",
            "Avaliação física",
            "Treinamento personalizado",
            "Alongamento e mobilidade",
            "Preparação física geral"
        };

        private bool IsOfficialCategory(int categoryId)
        {
            return categoryId > 0 &&
                _unitOfWork.GetRepository<Category>()
                    .GetAll(category => category.Id == categoryId &&
                        OfficialSessionCategories.Contains(category.CategoryName.Trim()))
                    .Any();
        }

        private bool IsValidDateRange(DateTime startDate, DateTime EndDate)
        {
            // Datas das aulas são armazenadas como horário civil de Brasília.
            // Não utilizar a hora local do servidor nem UTC para validar esse horário.
            return EndDate > startDate && startDate > BrazilClock.Now;
        }

        private bool IsSessionValidToUpdate(Session? session)
        {
            return session != null &&
                   session.EndDate >= BrazilClock.Now &&
                   session.StartDate > BrazilClock.Now &&
                   _unitOfWork.SessionRepository.GetCountOfBooksSlots(session.Id) == 0;
        }

        private bool IsSessionValidToRemove(Session? session)
        {
            return session != null &&
            session.StartDate > BrazilClock.Now &&
            _unitOfWork.SessionRepository.GetCountOfBooksSlots(session.Id) == 0;
        }

        #endregion

    }
}
