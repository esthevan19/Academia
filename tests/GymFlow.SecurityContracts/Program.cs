using System.Reflection;
using System.ComponentModel.DataAnnotations;
using GymManagementBLL.ViewModels.MemberViewModels;
using GymManagementBLL.ViewModels.TrainerViewModels;
using GymManagementBLL.ViewModels.AdminManamentViewModels;
using GymManagementPL.Controllers;
using GymManagementPL.Controllers.Api;
using GymManagementPL.Security;
using GymManagementBLL.Services.AttachmentService;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text;

// Verifica permissões diretamente nos metadados compilados dos controllers.
// Não acessa nem altera o banco de dados da academia.
var assertions = 0;

void AssertRole(Type controller, string? action, params string[] expected)
{
    var attributes = action is null
        ? controller.GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToArray()
        : controller.GetMethods().Single(m => m.Name == action)
            .GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToArray();

    var roleLists = attributes
        .Where(a => !string.IsNullOrWhiteSpace(a.Roles))
        .Select(a => a.Roles!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        .ToList();
    if (!roleLists.Any(actual => new HashSet<string>(actual, StringComparer.OrdinalIgnoreCase)
            .SetEquals(expected)))
        throw new Exception($"Permissão inesperada: {controller.Name}.{action ?? "(controller)"}, esperado: {string.Join(",", expected)}");

    assertions++;
}

void AssertProtectedWithJwt(Type controller)
{
    if (!controller.GetCustomAttributes<AuthorizeAttribute>(true)
        .Any(a => a.AuthenticationSchemes?.Contains("Bearer", StringComparison.OrdinalIgnoreCase) == true))
        throw new Exception($"Controller sem proteção JWT: {controller.Name}");
    assertions++;
}

AssertRole(typeof(MembersApiController), null, "SuperAdmin", "Admin", "Gerente", "Recepcionista");

// O key ring deve ficar fora das raízes publicadas e o caminho privado é permitido.
var pathContractRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "GymFlowKeyPathContracts"));
var publicPathRoot = Path.Combine(pathContractRoot, "wwwroot");
var contentPathRoot = Path.Combine(pathContractRoot, "application");
DataProtectionKeyPathValidator.EnsureOutsideRoots(
    Path.Combine(pathContractRoot, "private", "keys"), publicPathRoot, contentPathRoot);
assertions++;

void AssertKeyPathRejected(string candidate, string protectedRoot)
{
    try
    {
        DataProtectionKeyPathValidator.EnsureOutsideRoots(candidate, protectedRoot);
        throw new Exception($"Caminho público aceito para Data Protection: {candidate}");
    }
    catch (InvalidOperationException exception) when
        (exception.Message.Contains("wwwroot", StringComparison.OrdinalIgnoreCase) ||
         exception.Message.Contains("ContentRootPath", StringComparison.OrdinalIgnoreCase))
    {
        assertions++;
    }
}
AssertKeyPathRejected(Path.Combine(publicPathRoot, "private-keys"), publicPathRoot);
AssertKeyPathRejected(Path.Combine(contentPathRoot, "private-keys"), contentPathRoot);

void AssertMaxLength(Type model, string propertyName, int expected)
{
    var property = model.GetProperty(propertyName) ?? throw new Exception($"Campo ausente: {model.Name}.{propertyName}");
    var limit = property.GetCustomAttribute<StringLengthAttribute>()?.MaximumLength;
    if (limit != expected)
        throw new Exception($"Limite de {model.Name}.{propertyName} deve ser {expected}, recebido: {limit?.ToString() ?? "nenhum"}.");
    assertions++;
}
AssertMaxLength(typeof(CreateMemberViewModel), nameof(CreateMemberViewModel.Name), 50);
AssertMaxLength(typeof(CreateMemberViewModel), nameof(CreateMemberViewModel.Email), 100);
AssertMaxLength(typeof(CreateMemberViewModel), nameof(CreateMemberViewModel.Street), 50);
AssertMaxLength(typeof(MemberToUpdateViewModel), nameof(MemberToUpdateViewModel.Name), 50);
AssertMaxLength(typeof(MemberToUpdateViewModel), nameof(MemberToUpdateViewModel.Email), 100);
AssertMaxLength(typeof(MemberToUpdateViewModel), nameof(MemberToUpdateViewModel.Street), 50);
AssertMaxLength(typeof(CreateTrainerViewModel), nameof(CreateTrainerViewModel.Name), 50);
AssertMaxLength(typeof(CreateTrainerViewModel), nameof(CreateTrainerViewModel.Email), 100);
AssertMaxLength(typeof(CreateTrainerViewModel), nameof(CreateTrainerViewModel.Street), 50);
AssertMaxLength(typeof(TrainerToUpdateViewModel), nameof(TrainerToUpdateViewModel.Name), 50);
AssertMaxLength(typeof(TrainerToUpdateViewModel), nameof(TrainerToUpdateViewModel.Email), 100);
AssertMaxLength(typeof(TrainerToUpdateViewModel), nameof(TrainerToUpdateViewModel.Street), 50);
AssertMaxLength(typeof(CreateAdminViewModel), nameof(CreateAdminViewModel.FirstName), 50);
AssertMaxLength(typeof(CreateAdminViewModel), nameof(CreateAdminViewModel.LastName), 50);
AssertRole(typeof(MembersApiController), nameof(MembersApiController.Delete), "SuperAdmin", "Admin", "Gerente");
AssertRole(typeof(MemberController), nameof(MemberController.HealthRecordDetails), "SuperAdmin", "Admin", "Gerente");
AssertRole(typeof(MembershipsApiController), null, "SuperAdmin", "Admin", "Gerente", "Recepcionista");
AssertRole(typeof(MembershipsApiController), nameof(MembershipsApiController.Delete), "SuperAdmin", "Admin", "Gerente");
AssertRole(typeof(PlansApiController), null, "SuperAdmin", "Admin", "Gerente");
AssertRole(typeof(AdminsApiController), null, "SuperAdmin");
AssertRole(typeof(MyAccountApiController), null, "Aluno");
AssertRole(typeof(CheckInController), null, "Aluno");
AssertRole(typeof(BookingsApiController), nameof(BookingsApiController.Create), "SuperAdmin", "Admin", "Gerente", "Recepcionista");
AssertRole(typeof(BookingsApiController), nameof(BookingsApiController.MarkAttendance), "SuperAdmin", "Admin", "Gerente", "Recepcionista", "Instrutor");
AssertRole(typeof(BookingsApiController), nameof(BookingsApiController.Cancel), "SuperAdmin", "Admin", "Gerente", "Recepcionista");
AssertRole(typeof(SessionsApiController), nameof(SessionsApiController.Create), "SuperAdmin", "Admin", "Gerente", "Recepcionista");
AssertRole(typeof(TrainersApiController), null, "SuperAdmin", "Admin", "Gerente", "Instrutor");
AssertRole(typeof(TrainersApiController), nameof(TrainersApiController.Create), "SuperAdmin", "Admin", "Gerente");
AssertRole(typeof(TrainersApiController), nameof(TrainersApiController.Update), "SuperAdmin", "Admin", "Gerente");
AssertRole(typeof(TrainersApiController), nameof(TrainersApiController.Delete), "SuperAdmin", "Admin", "Gerente");
AssertRole(typeof(DashboardApiController), null, "SuperAdmin", "Admin", "Gerente", "Recepcionista");
AssertRole(typeof(ClassCheckInApiController), nameof(ClassCheckInApiController.MyTicket), "Aluno");
AssertRole(typeof(GymAccessApiController), nameof(GymAccessApiController.MyQr), "Aluno");
AssertRateLimit(typeof(GymAccessApiController).GetMethod(nameof(GymAccessApiController.MyQr))!, "access-qr");
AssertRole(typeof(ClassCheckInApiController), nameof(ClassCheckInApiController.ActiveSessions), "SuperAdmin", "Admin", "Gerente", "Recepcionista", "Instrutor");
AssertRole(typeof(ClassCheckInApiController), nameof(ClassCheckInApiController.Confirm), "SuperAdmin", "Admin", "Gerente", "Recepcionista", "Instrutor");

foreach (var controller in new[] {
    typeof(MembersApiController), typeof(MembershipsApiController),
    typeof(PlansApiController), typeof(AdminsApiController),
    typeof(MyAccountApiController), typeof(CheckInController),
    typeof(GymAccessApiController), typeof(ClassCheckInApiController),
    typeof(BookingsApiController), typeof(WorkoutsController),
    typeof(SessionsApiController)
}) AssertProtectedWithJwt(controller);

var logout = typeof(AccountController).GetMethod(nameof(AccountController.Logout))!;
if (!logout.IsDefined(typeof(HttpPostAttribute), true) ||
    !logout.IsDefined(typeof(ValidateAntiForgeryTokenAttribute), true))
    throw new Exception("Logout do site deve exigir POST e token antifalsificação.");
assertions++;


void AssertRateLimit(MethodInfo method, string expectedPolicy)
{
    var attribute = method.GetCustomAttribute<EnableRateLimitingAttribute>();
    if (attribute?.PolicyName != expectedPolicy)
        throw new Exception($"Política de limite ausente ou incorreta: {method.DeclaringType?.Name}.{method.Name}");
    assertions++;
}

AssertRateLimit(typeof(AuthController).GetMethod(nameof(AuthController.Login))!, "auth-login");
AssertRateLimit(typeof(AccountController).GetMethods().Single(m => m.Name == nameof(AccountController.Login) && m.GetParameters().Length == 1), "auth-login");
AssertRateLimit(typeof(RegisterController).GetMethods().Single(m => m.Name == nameof(RegisterController.Index) && m.GetParameters().Length == 1), "public-register");


var uploadTestRoot = Path.Combine(Path.GetTempPath(), "GymFlowUploadTests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(uploadTestRoot);
try
{
    var uploadService = new AttachmentService(new TestWebHostEnvironment(uploadTestRoot),
        NullLogger<AttachmentService>.Instance);

    var htmlBytes = Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>");
    using var htmlStream = new MemoryStream(htmlBytes);
    var disguisedHtml = new FormFile(htmlStream, 0, htmlBytes.Length, "PhotoFile", "payload.jpg");
    if (uploadService.Upload("members", disguisedHtml) is not null)
        throw new Exception("Upload aceitou HTML disfarçado de JPEG.");

    var pngSignature = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    using var pngStream = new MemoryStream(pngSignature);
    var validPng = new FormFile(pngStream, 0, pngSignature.Length, "PhotoFile", "photo.png");
    var savedName = uploadService.Upload("members", validPng);
    if (string.IsNullOrWhiteSpace(savedName) ||
        !File.Exists(Path.Combine(uploadTestRoot, "images", "members", savedName)))
        throw new Exception("Upload de PNG válido não foi salvo na pasta permitida.");

    using var traversalStream = new MemoryStream(pngSignature);
    var traversalFile = new FormFile(traversalStream, 0, pngSignature.Length, "PhotoFile", "photo.png");
    if (uploadService.Upload("../outside", traversalFile) is not null)
        throw new Exception("Upload aceitou pasta fora da lista permitida.");

    if (uploadService.Delete("../" + savedName, "members") ||
        uploadService.Delete(savedName, "../outside") ||
        !uploadService.Delete(savedName, "members"))
        throw new Exception("Proteção contra path traversal na exclusão de imagens falhou.");

    using var oversizedStream = new MemoryStream(new byte[5 * 1024 * 1024 + 1]);
    var oversized = new FormFile(oversizedStream, 0, oversizedStream.Length, "PhotoFile", "large.png");
    if (uploadService.Upload("members", oversized) is not null)
        throw new Exception("Upload acima de 5 MB foi aceito.");

    assertions += 5;
    Console.WriteLine("OK: upload valida assinatura, extensão, tamanho e caminhos de arquivo.");
}
finally
{
    if (Directory.Exists(uploadTestRoot))
        Directory.Delete(uploadTestRoot, recursive: true);
}


Console.WriteLine($"GymFlow: {assertions} verificações de segurança aprovadas.");

sealed class TestWebHostEnvironment : IWebHostEnvironment
{
    public TestWebHostEnvironment(string root)
    {
        WebRootPath = root;
        ContentRootPath = root;
    }

    public string ApplicationName { get; set; } = "GymFlow.SecurityTests";
    public string EnvironmentName { get; set; } = "Testing";
    public string ContentRootPath { get; set; }
    public string WebRootPath { get; set; }
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
}
