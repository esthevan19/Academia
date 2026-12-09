using Mapster;
using GymManagementBLL.ViewModels.AdminManamentViewModels;
using GymManagementBLL.ViewModels.BookingViewModels;
using GymManagementBLL.ViewModels.MembershipViewModels;
using GymManagementBLL.ViewModels.MemberViewModels;
using GymManagementBLL.ViewModels.PlanViewModels;
using GymManagementBLL.ViewModels.SessionViewModels;
using GymManagementBLL.ViewModels.TrainerViewModels;
using GymManagementDAL.Entities;

namespace GymManagementBLL;

/// <summary>
/// Centraliza os mapeamentos da aplicação usando Mapster (licença MIT),
/// evitando dependência de licença comercial para executar o GymFlow.
/// </summary>
public sealed class MappingProfiles : IRegister
{
    public void Register(TypeAdapterConfig config)
    {
        ConfigureMemberMappings(config);
        ConfigureTrainerMappings(config);
        ConfigurePlanMappings(config);
        ConfigureSessionMappings(config);
        ConfigureMembershipMappings(config);
        ConfigureBookingMappings(config);
        ConfigureAdminMappings(config);
    }

    private static void ConfigureMemberMappings(TypeAdapterConfig config)
    {
        config.NewConfig<Member, MemberViewModel>()
            .Map(dest => dest.Address,
                src => $"{src.Address.BuildingNumber} , {src.Address.Street} , {src.Address.City}")
            .Map(dest => dest.Gender, src => src.Gender.ToString())
            .Map(dest => dest.DateOfBirth, src => src.DateOfBirth.ToShortDateString());

        config.NewConfig<CreateMemberViewModel, Member>()
            .Map(dest => dest.Address, src => new Address
            {
                City = src.City,
                Street = src.Street,
                BuildingNumber = src.BuildingNumber
            })
            .Map(dest => dest.HealthRecord, src => src.HealthRecordViewModel);

        config.NewConfig<HealthRecord, HealthRecordViewModel>();
        config.NewConfig<HealthRecordViewModel, HealthRecord>();

        config.NewConfig<Member, MemberToUpdateViewModel>()
            .Map(dest => dest.City, src => src.Address.City)
            .Map(dest => dest.Street, src => src.Address.Street)
            .Map(dest => dest.BuildingNumber, src => src.Address.BuildingNumber);

        config.NewConfig<MemberToUpdateViewModel, Member>()
            .Ignore(dest => dest.Photo)
            .AfterMapping((src, dest) =>
            {
                dest.Address.City = src.City;
                dest.Address.Street = src.Street;
                dest.Address.BuildingNumber = src.BuildingNumber;
                dest.UpdatedAt = DateTime.UtcNow;
            });
    }

    private static void ConfigureTrainerMappings(TypeAdapterConfig config)
    {
        config.NewConfig<Trainer, TrainerViewModel>()
            .Map(dest => dest.Address,
                src => $"{src.Address.BuildingNumber} , {src.Address.Street} , {src.Address.City}")
            .Map(dest => dest.DateOfBirth, src => src.DateOfBirth.ToString());

        config.NewConfig<CreateTrainerViewModel, Trainer>()
            .Map(dest => dest.Address, src => new Address
            {
                City = src.City,
                Street = src.Street,
                BuildingNumber = src.BuildingNumber
            });

        config.NewConfig<Trainer, TrainerToUpdateViewModel>()
            .Map(dest => dest.City, src => src.Address.City)
            .Map(dest => dest.Street, src => src.Address.Street)
            .Map(dest => dest.BuildingNumber, src => src.Address.BuildingNumber);

        config.NewConfig<TrainerToUpdateViewModel, Trainer>()
            .AfterMapping((src, dest) =>
            {
                dest.Address.City = src.City;
                dest.Address.Street = src.Street;
                dest.Address.BuildingNumber = src.BuildingNumber;
                dest.UpdatedAt = DateTime.UtcNow;
            });
    }

    private static void ConfigurePlanMappings(TypeAdapterConfig config)
    {
        config.NewConfig<Plan, PlanViewModel>();
        config.NewConfig<Plan, UpdatePlanViewModel>()
            .Map(dest => dest.PlanName, src => src.Name);
        config.NewConfig<UpdatePlanViewModel, Plan>()
            .Map(dest => dest.Name, src => src.PlanName)
            .Map(dest => dest.UpdatedAt, _ => DateTime.UtcNow);
    }

    private static void ConfigureSessionMappings(TypeAdapterConfig config)
    {
        config.NewConfig<Session, SessionViewModel>()
            .Map(dest => dest.TrainerName, src => src.SessionTrainer.Name)
            .Map(dest => dest.CategoryName, src => src.SessionCategory.CategoryName)
            .Ignore(dest => dest.AvailableSlots);

        config.NewConfig<CreateSessionViewModel, Session>();
        config.NewConfig<Session, UpdateSessionViewModel>();
        config.NewConfig<UpdateSessionViewModel, Session>();

        config.NewConfig<Category, CategorySelectViewModel>()
            .Map(dest => dest.Name, src => src.CategoryName);
        config.NewConfig<Trainer, TrainerSelectViewModel>();
    }

    private static void ConfigureMembershipMappings(TypeAdapterConfig config)
    {
        config.NewConfig<Membership, MembershipViewModel>()
            .Map(dest => dest.StartDate, src => src.CreatedAt)
            .Map(dest => dest.PlanName, src => src.Plan.Name)
            .Map(dest => dest.MemberName, src => src.Member.Name);

        config.NewConfig<Membership, MembershipForMemberViewModel>()
            .Map(dest => dest.MemberName, src => src.Member.Name)
            .Map(dest => dest.PlanName, src => src.Plan.Name)
            .Map(dest => dest.StartDate, src => src.CreatedAt);

        config.NewConfig<CreateMembershipViewModel, Membership>();
        config.NewConfig<Plan, PlanSelectListViewModel>();
        config.NewConfig<Member, MemberSelectListViewModel>();
    }

    private static void ConfigureBookingMappings(TypeAdapterConfig config)
    {
        config.NewConfig<Booking, MemberForSessionViewModel>()
            .Map(dest => dest.MemberName, src => src.Member.Name)
            .Map(dest => dest.BookingDate, src => src.CreatedAt);

        config.NewConfig<CreateBookingViewModel, Booking>()
            .Map(dest => dest.IsAttended, _ => false);
    }

    private static void ConfigureAdminMappings(TypeAdapterConfig config)
    {
        config.NewConfig<ApplicationUser, AdminListViewModel>();
        config.NewConfig<CreateAdminViewModel, ApplicationUser>();
        config.NewConfig<EditAdminViewModel, ApplicationUser>();
        config.NewConfig<ApplicationUser, EditAdminViewModel>();
        config.NewConfig<ApplicationUser, ManageRolesViewModel>()
            .Map(dest => dest.UserId, src => src.Id)
            .Map(dest => dest.Email, src => src.Email);
    }
}
