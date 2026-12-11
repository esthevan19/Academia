using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using GymManagementDAL.Data.Contexts;
using GymManagementDAL.Data.DataSeed;
using GymManagementDAL.Entities;
using GymManagementDAL.Entities.Enums;
using GymManagementBLL.Services.Classes;
using GymManagementPL.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

var connection = Environment.GetEnvironmentVariable("GYMFLOW_TEST_SQL") ?? "";
if (!connection.Contains("Database=GymFlowMvcIntegration", StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Use exclusivamente o banco efêmero GymFlowMvcIntegration.");

var options = new DbContextOptionsBuilder<GymDbContext>()
    .UseSqlServer(connection, sql => sql.EnableRetryOnFailure(3)).Options;
var dataProtectionPath = Path.Combine(Path.GetTempPath(), "GymFlowDataProtection-" + Guid.NewGuid().ToString("N"));

// A suíte de testes só roda em banco local do GitHub Actions e apaga todos os dados.
using (var db = new GymDbContext(options))
{
    Exception? last = null;
    var created = false;
    for (var attempt = 0; attempt < 20 && !created; attempt++)
    {
        try { db.Database.EnsureCreated(); created = true; }
        catch (Exception ex) { last = ex; Thread.Sleep(TimeSpan.FromSeconds(3)); }
    }
    if (!created) throw new Exception("SQL Server de testes indisponível.", last);
}

try
{
    using var factory = new WebApplicationFactory<GymManagementPL.Program>()
        .WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:DefaultConnection", connection);
            builder.UseSetting("Database:ApplyMigrations", "false");
            builder.UseSetting("Jwt:Key", "IntegrationOnlyJwtForStudentBookings-TestHost-2026");
            builder.UseSetting("DataProtection:KeysDirectory", dataProtectionPath);
            builder.ConfigureTestServices(services =>
            {
                // Autenticação falsa APENAS no processo de teste; nunca no site publicado.
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = "CiTest";
                    options.DefaultChallengeScheme = "CiTest";
                    options.DefaultForbidScheme = "CiTest";
                }).AddScheme<AuthenticationSchemeOptions, CiAuthenticationHandler>("CiTest", _ => { });
            });
            builder.ConfigureLogging(logging => { logging.AddConsole(); logging.SetMinimumLevel(LogLevel.Information); });
        });

    using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri("https://localhost")
    });

    using var healthResponse = await client.GetAsync("/api/health");
    var expectedHeaders = new Dictionary<string, string>
    {
        ["X-Content-Type-Options"] = "nosniff",
        ["X-Frame-Options"] = "SAMEORIGIN",
        ["Referrer-Policy"] = "strict-origin-when-cross-origin",
        ["Permissions-Policy"] = "camera=(self), microphone=(), geolocation=()"
    };
    foreach (var header in expectedHeaders)
    {
        if (!healthResponse.Headers.TryGetValues(header.Key, out var values) ||
            !values.Contains(header.Value))
            throw new Exception($"Cabeçalho de segurança ausente ou incorreto: {header.Key}.");
    }
    var health = await healthResponse.Content.ReadAsStringAsync();
    using var healthJson = JsonDocument.Parse(health);
    var healthRoot = healthJson.RootElement;
    var hasRevision = healthRoot.TryGetProperty("revision", out var revision) &&
                      !string.IsNullOrWhiteSpace(revision.GetString());
    if (!healthRoot.TryGetProperty("dataProtectionKeysPersisted", out var keysPersisted) ||
        !keysPersisted.GetBoolean())
        throw new Exception("Health check não confirmou persistência das chaves Data Protection no ambiente Production.");
    if (healthResponse.StatusCode != HttpStatusCode.OK ||
        !healthRoot.TryGetProperty("application", out var application) ||
        application.GetString() != "GymFlow" ||
        !healthRoot.TryGetProperty("status", out var healthStatus) ||
        healthStatus.GetString() != "ok" || !hasRevision)
        throw new InvalidOperationException($"Verificação pública de saúde falhou: HTTP {(int)healthResponse.StatusCode}. Body={health[..Math.Min(500, health.Length)]}");
    Console.WriteLine($"OK: /api/health confirma conexão ao SQL de teste e revisão {revision.GetString()}.");

    using var pageResponse = await client.GetAsync("/Member/Create");
    var html = await pageResponse.Content.ReadAsStringAsync();
    if (pageResponse.StatusCode != HttpStatusCode.OK || !html.Contains("Cadastrar aluno", StringComparison.OrdinalIgnoreCase)
        || !html.Contains("HealthRecordViewModel.Height", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException($"GET /Member/Create falhou: HTTP {(int)pageResponse.StatusCode}. Html={html[..Math.Min(600, html.Length)]}");

    Console.WriteLine("OK: GET /Member/Create renderiza o formulário real para SuperAdmin.");

    // Confirma que o key ring foi gravado e pode ser lido por um novo provider,
    // simulando a reciclagem do AppPool/reinicialização da aplicação.
    var keyFiles = Directory.GetFiles(dataProtectionPath, "key-*.xml");
    if (keyFiles.Length == 0 || !File.Exists(Path.Combine(dataProtectionPath, ".gymflow-data-protection-probe")) )
        throw new Exception("Data Protection não persistiu nenhuma chave no diretório configurado.");
    var protector = factory.Services.GetRequiredService<IDataProtectionProvider>()
        .CreateProtector("GymFlow.MvcIntegration.Persistence");
    var protectedValue = protector.Protect("chave-persistente-ok");
    var restartedServices = new ServiceCollection();
    restartedServices.AddDataProtection()
        .SetApplicationName("GymFlow")
        .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionPath));
    using (var restartedProvider = restartedServices.BuildServiceProvider())
    {
        var restartedDataProtection = restartedProvider.GetRequiredService<IDataProtectionProvider>();
        var recovered = restartedDataProtection
            .CreateProtector("GymFlow.MvcIntegration.Persistence")
            .Unprotect(protectedValue);
        if (recovered != "chave-persistente-ok")
            throw new Exception("Um novo provider não conseguiu ler o key ring persistido.");

        var persistedMarker = restartedDataProtection
            .CreateProtector("GymFlow.StartupProbe")
            .Unprotect(File.ReadAllText(Path.Combine(dataProtectionPath, ".gymflow-data-protection-probe")));
        if (persistedMarker != "GymFlow.DataProtection.KeyRing.Persistent.v1")
            throw new Exception("O marcador persistente do key ring não pôde ser recuperado após reinicialização.");
    }
    Console.WriteLine("OK: Data Protection persiste chaves e marcador e permite descriptografar após reinicialização.");



    var tokenInput = Regex.Match(html, @"<input(?=[^>]*name=""__RequestVerificationToken"")[^>]*>", RegexOptions.IgnoreCase);
    var tokenValue = Regex.Match(tokenInput.Value, @"value=""([^""]+)""", RegexOptions.IgnoreCase);
    if (!tokenValue.Success) throw new InvalidOperationException("Formulário não possui antiforgery token.");
    var suffix = Guid.NewGuid().ToString("N")[..8];
    var formData = new Dictionary<string, string>
    {
        ["__RequestVerificationToken"] = WebUtility.HtmlDecode(tokenValue.Groups[1].Value),
        ["Name"] = "Aluno Teste Integracao",
        ["Email"] = $"aluno-{suffix}@example.com",
        ["Phone"] = "51987654321",
        ["DateOfBirth"] = "2002-05-20",
        ["Gender"] = "1",
        ["Street"] = "Rua Teste",
        ["City"] = "Parobe",
        ["BuildingNumber"] = "123",
        ["HealthRecordViewModel.Height"] = "1,75",
        ["HealthRecordViewModel.Weight"] = "70,5",
        ["HealthRecordViewModel.BloodType"] = "O+",
        ["HealthRecordViewModel.Note"] = "Cadastro de integração em banco descartável"
    };

    using var postResponse = await client.PostAsync("/Member/CreateMember", new FormUrlEncodedContent(formData));
    var postHtml = await postResponse.Content.ReadAsStringAsync();
    if (postResponse.StatusCode != HttpStatusCode.Redirect ||
        postResponse.Headers.Location?.ToString() is not ("/Member" or "/Member/Index"))
        throw new InvalidOperationException($"POST /Member/CreateMember falhou: HTTP {(int)postResponse.StatusCode}. Location={postResponse.Headers.Location}. Html={postHtml[..Math.Min(1000, postHtml.Length)]}");

    // Testa persistência contra OUTRA instância/consulta EF, sem dados simulados.
    using (var verify = new GymDbContext(options))
    {
        var student = await verify.Members.AsNoTracking().Include(x => x.HealthRecord)
            .SingleOrDefaultAsync(x => x.Email == formData["Email"]);
        if (student is null || student.Name != formData["Name"] || student.HealthRecord is null ||
            student.HealthRecord.BloodType != "O+")
            throw new InvalidOperationException("Cadastro MVC não foi persistido com ficha de saúde.");
    }
    using var listResponse = await client.GetAsync("/Member/Index");
    var listHtml = await listResponse.Content.ReadAsStringAsync();
    if (listResponse.StatusCode != HttpStatusCode.OK || !listHtml.Contains(formData["Name"]))
        throw new InvalidOperationException("Aluno salvo no banco não aparece na listagem MVC.");

    Console.WriteLine("OK: POST cadastro com antiforgery, persistência SQL e listagem MVC.");



    var newPlanName = "Plano MVC " + Guid.NewGuid().ToString("N")[..7];
    using (var createPlanPage = await client.GetAsync("/Plan/Create"))
    {
        var planHtml = await createPlanPage.Content.ReadAsStringAsync();
        if (createPlanPage.StatusCode != HttpStatusCode.OK || !planHtml.Contains("Cadastrar novo plano"))
            throw new Exception("Tela de cadastro de plano não abriu.");
        var planTokenInput = Regex.Match(planHtml, @"<input(?=[^>]*name=""__RequestVerificationToken"")[^>]*>", RegexOptions.IgnoreCase);
        var planToken = Regex.Match(planTokenInput.Value, @"value=""([^""]+)""", RegexOptions.IgnoreCase);
        if (!planToken.Success) throw new Exception("Cadastro de plano sem antiforgery.");
        using var createPlanReply = await client.PostAsync("/Plan/Create", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(planToken.Groups[1].Value),
                ["PlanName"] = newPlanName,
                ["Description"] = "Plano de integração automatizada",
                ["DurationDays"] = "30",
                ["Price"] = "129,90"
            }));
        if (createPlanReply.StatusCode != HttpStatusCode.Redirect)
            throw new Exception("Falha no POST de criação de plano: " + (int)createPlanReply.StatusCode);
        using var plansDb = new GymDbContext(options);
        if (!await plansDb.Plans.AsNoTracking().AnyAsync(x => x.Name == newPlanName && x.Price == 129.90m))
            throw new Exception("Plano não persistiu preço em reais corretamente no SQL.");
    }
    Console.WriteLine("OK: cadastro MVC de plano com antiforgery, preço pt-BR e persistência SQL.");

    // Edição: o nome deve ser editável e persistir junto com os demais campos.
    using (var planLookup = new GymDbContext(options))
    {
        var editablePlan = await planLookup.Plans.AsNoTracking().SingleAsync(x => x.Name == newPlanName);
        using var editPage = await client.GetAsync($"/Plan/Edit/{editablePlan.Id}");
        var editHtml = await editPage.Content.ReadAsStringAsync();
        if (editPage.StatusCode != HttpStatusCode.OK ||
            !editHtml.Contains("name=\"PlanName\"", StringComparison.Ordinal) ||
            Regex.IsMatch(editHtml, @"<input[^>]*name=""PlanName""[^>]*readonly", RegexOptions.IgnoreCase))
            throw new Exception("O campo Nome do plano não está editável na tela MVC.");
        var editTokenInput = Regex.Match(editHtml, @"<input(?=[^>]*name=""__RequestVerificationToken"")[^>]*>", RegexOptions.IgnoreCase);
        var editToken = Regex.Match(editTokenInput.Value, @"value=""([^""]+)""", RegexOptions.IgnoreCase);
        if (!editToken.Success) throw new Exception("Edição do plano sem token antiforgery.");

        var renamed = "Plano renomeado " + Guid.NewGuid().ToString("N")[..7];
        using var editReply = await client.PostAsync($"/Plan/Edit/{editablePlan.Id}", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(editToken.Groups[1].Value),
                ["PlanName"] = renamed,
                ["Description"] = "Plano de integração automatizada atualizado",
                ["DurationDays"] = "45",
                ["Price"] = "149,90"
            }));
        if (editReply.StatusCode != HttpStatusCode.Redirect)
            throw new Exception($"Edição do plano não redirecionou: HTTP {(int)editReply.StatusCode}.");
        planLookup.ChangeTracker.Clear();
        var updated = await planLookup.Plans.AsNoTracking().SingleAsync(x => x.Id == editablePlan.Id);
        if (updated.Name != renamed || updated.DurationDays != 45 || updated.Price != 149.90m)
            throw new Exception("Nome, duração e preço do plano não foram persistidos corretamente.");
        
        // Desativar um plano impede novas vendas, mas não interrompe matrículas já pagas.
        var student = await planLookup.Members.AsNoTracking().SingleAsync(x => x.Email == formData["Email"]);
        var activeMembership = new Membership
        {
            MemberId = student.Id, PlanId = editablePlan.Id,
            CreatedAt = BrazilClock.Now.AddDays(-10), EndDate = BrazilClock.Now.AddDays(20)
        };
        planLookup.Memberships.Add(activeMembership);
        await planLookup.SaveChangesAsync();

        using var deactivatePlan = await client.PostAsync($"/Plan/Activate/{editablePlan.Id}",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(editToken.Groups[1].Value)
            }));
        if (deactivatePlan.StatusCode != HttpStatusCode.Redirect)
            throw new Exception("Não foi possível desativar plano com matrícula ativa.");
        planLookup.ChangeTracker.Clear();
        var inactivePlan = await planLookup.Plans.AsNoTracking().SingleAsync(x => x.Id == editablePlan.Id);
        var stillActiveMembership = await planLookup.Memberships.AsNoTracking()
            .SingleAsync(x => x.MemberId == student.Id && x.PlanId == editablePlan.Id);
        if (inactivePlan.IsActive || stillActiveMembership.EndDate <= BrazilClock.Now)
            throw new Exception("Desativar o plano interrompeu indevidamente uma matrícula vigente.");

        var otherMember = new Member
        {
            Name = "Aluno Plano Inativo",
            Email = "plano-inativo-" + Guid.NewGuid().ToString("N")[..8] + "@example.com",
            Phone = "519" + Random.Shared.Next(10000000, 99999999).ToString(),
            DateOfBirth = new DateOnly(2000, 1, 1), Gender = Gender.Male,
            Photo = "default-avatar.png",
            Address = new Address { BuildingNumber = 2, Street = "Rua Teste", City = "Parobe" },
            HealthRecord = new HealthRecord { Weight = 70m, Height = 1.70m, BloodType = "O+" }
        };
        planLookup.Members.Add(otherMember);
        await planLookup.SaveChangesAsync();
        using (var membershipScope = factory.Services.CreateScope())
        {
            var membershipService = membershipScope.ServiceProvider.GetRequiredService<GymManagementBLL.Services.Interfaces.IMembershipService>();
            var createdForInactivePlan = membershipService.CreateMembership(
                new GymManagementBLL.ViewModels.MembershipViewModels.CreateMembershipViewModel
                {
                    MemberId = otherMember.Id, PlanId = editablePlan.Id
                });
            if (createdForInactivePlan)
                throw new Exception("O sistema vendeu matrícula nova em um plano desativado.");
        }

        using var reactivatePlan = await client.PostAsync($"/Plan/Activate/{editablePlan.Id}",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(editToken.Groups[1].Value)
            }));
        if (reactivatePlan.StatusCode != HttpStatusCode.Redirect)
            throw new Exception("Não foi possível reativar o plano.");
        planLookup.ChangeTracker.Clear();
        if (!await planLookup.Plans.AsNoTracking().AnyAsync(x => x.Id == editablePlan.Id && x.IsActive))
            throw new Exception("Plano não voltou ao estado ativo.");

        // Mesmo vencida, a matrícula preserva os termos comerciais que foram vendidos.
        var expiredMembership = await planLookup.Memberships
            .SingleAsync(x => x.MemberId == student.Id && x.PlanId == editablePlan.Id);
        expiredMembership.EndDate = BrazilClock.Now.AddDays(-30);
        await planLookup.SaveChangesAsync();

        // A alteração do plano deve refletir nas matrículas vinculadas.
        var historicalRename = "Plano atualizado com matrícula " + Guid.NewGuid().ToString("N")[..6];
        using var historicalEdit = await client.PostAsync($"/Plan/Edit/{editablePlan.Id}",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(editToken.Groups[1].Value),
                ["PlanName"] = historicalRename,
                ["Description"] = "Plano atualizado preservando a matrícula",
                ["DurationDays"] = "60",
                ["Price"] = "199,90"
            }));
        if (historicalEdit.StatusCode != HttpStatusCode.Redirect)
            throw new Exception("Edição de plano com matrícula vinculada não foi permitida.");
        planLookup.ChangeTracker.Clear();
        var preservedPlan = await planLookup.Plans.AsNoTracking().SingleAsync(x => x.Id == editablePlan.Id);
        if (preservedPlan.Name != historicalRename || preservedPlan.DurationDays != 60 || preservedPlan.Price != 199.90m)
            throw new Exception("A edição do plano com matrícula vinculada não foi persistida.");

        // Valida o mesmo ViewModel que alimenta a tela, consultando o serviço real
        // após limpar o ChangeTracker e persistir a alteração em outro request HTTP.
        using (var membershipScopeAfterRename = factory.Services.CreateScope())
        {
            var membershipServiceAfterRename = membershipScopeAfterRename.ServiceProvider
                .GetRequiredService<GymManagementBLL.Services.Interfaces.IMembershipService>();
            var membershipRowsAfterRename = membershipServiceAfterRename.GetAllMemberships();
            if (!membershipRowsAfterRename.Any(x => x.PlanName == historicalRename))
                throw new Exception("O serviço de matrículas não retornou o nome atualizado do plano.");
        }

        using var membershipListAfterRename = await client.GetAsync("/Membership/Index");
        var membershipListHtmlAfterRename = await membershipListAfterRename.Content.ReadAsStringAsync();
        if (membershipListAfterRename.StatusCode != HttpStatusCode.OK)
            throw new Exception($"A tela de matrículas não abriu após renomear o plano: HTTP {(int)membershipListAfterRename.StatusCode}.");

        using var deleteReply = await client.PostAsync($"/Plan/Delete/{editablePlan.Id}",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(editToken.Groups[1].Value)
            }));
        if (deleteReply.StatusCode != HttpStatusCode.Redirect)
            throw new Exception("A tentativa de exclusão protegida não retornou ao índice.");
        if (!await planLookup.Plans.AsNoTracking().AnyAsync(x => x.Id == editablePlan.Id))
            throw new Exception("Plano com matrícula histórica foi excluído indevidamente.");
        
        // Plano sem qualquer matrícula pode ser removido.
        var disposablePlan = new Plan
        {
            Name = "Plano descartável " + Guid.NewGuid().ToString("N")[..7],
            Description = "Plano sem matrícula para teste",
            DurationDays = 15, Price = 49.90m, IsActive = true
        };
        planLookup.Plans.Add(disposablePlan);
        await planLookup.SaveChangesAsync();
        using var deleteOrphan = await client.PostAsync($"/Plan/Delete/{disposablePlan.Id}",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(editToken.Groups[1].Value)
            }));
        if (deleteOrphan.StatusCode != HttpStatusCode.Redirect ||
            await planLookup.Plans.AsNoTracking().AnyAsync(x => x.Id == disposablePlan.Id))
            throw new Exception("Plano sem matrícula não foi excluído.");
    }
    Console.WriteLine("OK: edição de plano com matrícula vinculada; exclusão de plano sem vínculos; bloqueio de exclusão com histórico.");

    // Em banco SQL descartável, validar o ciclo real de presença em aula via QR,
    // sem manipular matrículas ou alunos da MonsterASP.
    int studentId;
    string testEmail;
    string password;
    using (var attendanceDb = new GymDbContext(options))
    {
        var student = await attendanceDb.Members.SingleAsync(x => x.Email == formData["Email"]);
        studentId = student.Id;
        var instructor = new Trainer
        {
            Name = "Professor Integração",
            Email = "professor-" + Guid.NewGuid().ToString("N")[..8] + "@example.com",
            Phone = "51999999998",
            DateOfBirth = new DateOnly(1995, 2, 1), Gender = Gender.Male,
            Specialties = Specialties.Musculacao,
            Address = new Address { BuildingNumber = 20, City = "Parobe", Street = "Rua Teste" }
        };
        var category = new Category { CategoryName = "Treinamento funcional" };
        var plan = new Plan { Name = "Mensal Integração QR", Description = "Plano de testes", DurationDays = 30, Price = 100m, IsActive = true };
        attendanceDb.Trainers.Add(instructor);
        attendanceDb.Categories.Add(category);
        attendanceDb.Plans.Add(plan);
        await attendanceDb.SaveChangesAsync();

        var brazilTime = BrazilClock.Now;
        var activeClass = new Session
        {
            Description = "Aula de integração QR", Capacity = 10,
            StartDate = brazilTime.AddMinutes(-5), EndDate = brazilTime.AddMinutes(50),
            TrainerId = instructor.Id, CategoryId = category.Id
        };
        attendanceDb.Sessions.Add(activeClass);
        attendanceDb.Memberships.Add(new Membership
        {
            MemberId = student.Id, PlanId = plan.Id, CreatedAt = brazilTime.AddDays(-61),
            EndDate = brazilTime.AddDays(-31)
        });
        await attendanceDb.SaveChangesAsync();
        using var enrollmentPage = await client.GetAsync("/Membership/Create");
        enrollmentPage.EnsureSuccessStatusCode();
        var enrollmentHtml = await enrollmentPage.Content.ReadAsStringAsync();
        var enrollmentInput = Regex.Match(enrollmentHtml, @"<input(?=[^>]*name=""__RequestVerificationToken"")[^>]*>");
        var enrollmentToken = Regex.Match(enrollmentInput.Value, @"value=""([^""]+)""");
        if (!enrollmentToken.Success) throw new Exception("Matrícula sem token antiforgery.");
        var renewal = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(enrollmentToken.Groups[1].Value),
            ["MemberId"] = student.Id.ToString(),
            ["PlanId"] = plan.Id.ToString()
        };
        using var renewed = await client.PostAsync("/Membership/Create", new FormUrlEncodedContent(renewal));
        if (renewed.StatusCode != HttpStatusCode.Redirect)
            throw new Exception($"Renovação MVC do mesmo plano falhou com HTTP {(int)renewed.StatusCode}.");
        using var repeatedRenewal = await client.PostAsync("/Membership/Create", new FormUrlEncodedContent(renewal));
        if (repeatedRenewal.StatusCode != HttpStatusCode.OK ||
            (await repeatedRenewal.Content.ReadAsStringAsync()).Contains("Matrícula criada com sucesso.", StringComparison.Ordinal))
            throw new Exception("O MVC deve recusar outra renovação enquanto existe matrícula vigente.");
        var enrollmentHistory = await attendanceDb.Memberships.AsNoTracking()
            .Where(x => x.MemberId == student.Id && x.PlanId == plan.Id).OrderBy(x => x.CreatedAt).ToListAsync();
        if (enrollmentHistory.Count != 2 || enrollmentHistory[0].EndDate != brazilTime.AddDays(-31) ||
            enrollmentHistory[1].EndDate <= BrazilClock.Now)
            throw new Exception("A renovação não preservou o histórico ou não ativou a matrícula.");
        Console.WriteLine("OK: o MVC renovou o mesmo plano, preservou o histórico e recusou uma matrícula repetida.");

        attendanceDb.Bookings.Add(new Booking { MemberId = student.Id, SessionId = activeClass.Id });
        await attendanceDb.SaveChangesAsync();

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Jwt:Key"] = "IntegrationOnlySecretForQrCheckin2026-Long-Key-456" }).Build();
        var attendance = new ClassAttendanceService(attendanceDb, configuration);
        var ticket = await attendance.IssueAsync(student.Id, activeClass.Id);
        if (!ticket.Success || ticket.Code?.Length != 8)
            throw new Exception("Falha ao gerar código de presença para aluno com reserva.");
        var png = QRCoder.PngByteQRCodeHelper.GetQRCode(
            $"GYMFLOW-CLASS:{activeClass.Id}:{ticket.Code}", QRCoder.QRCodeGenerator.ECCLevel.Q, 6);
        if (png.Length < 100 || png[0] != 137 || png[1] != 80 || png[2] != 78 || png[3] != 71)
            throw new Exception("A imagem PNG do QR não foi gerada corretamente.");
        var rejected = await attendance.ConfirmAsync(activeClass.Id, "0000000X");
        if (rejected.Success) throw new Exception("Código de QR inválido foi aceito.");
        var valid = await attendance.ConfirmAsync(activeClass.Id, ticket.Code);
        if (!valid.Success) throw new Exception("Código de QR válido não registrou presença: " + valid.Message);
        var repeat = await attendance.ConfirmAsync(activeClass.Id, ticket.Code);
        if (repeat.Success) throw new Exception("Código de presença foi reutilizado após presença marcada.");
        attendanceDb.ChangeTracker.Clear();
        if (!await attendanceDb.Bookings.AsNoTracking().AnyAsync(x =>
                x.MemberId == student.Id && x.SessionId == activeClass.Id && x.IsAttended))
            throw new Exception("Presença de QR não foi persistida no SQL Server.");
        using var createPage = await client.GetAsync("/Session/Create");
        createPage.EnsureSuccessStatusCode();
        var classForm = await createPage.Content.ReadAsStringAsync();
        var classInput = Regex.Match(classForm, @"<input(?=[^>]*name=""__RequestVerificationToken"")[^>]*>");
        var classToken = Regex.Match(classInput.Value, @"value=""([^""]+)""");
        if (!classToken.Success) throw new Exception("O formulário de aula não emitiu o token antiforgery.");

        const string description = "Funcional integrado no site e aplicativo";
        var future = brazilTime.AddDays(1);
        using var classResponse = await client.PostAsync("/Session/Create", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(classToken.Groups[1].Value),
                ["Description"] = description,
                ["TrainerId"] = instructor.Id.ToString(),
                ["CategoryId"] = category.Id.ToString(),
                ["Capacity"] = "1",
                ["StartDate"] = future.ToString("yyyy-MM-ddTHH:mm"),
                ["EndDate"] = future.AddHours(1).ToString("yyyy-MM-ddTHH:mm")
            }));
        if (classResponse.StatusCode != HttpStatusCode.Redirect)
            throw new Exception($"Cadastro MVC da aula falhou com HTTP {(int)classResponse.StatusCode}.");
        var newClass = await attendanceDb.Sessions.AsNoTracking().SingleAsync(x => x.Description == description);

        // Um mesmo professor não pode conduzir duas aulas em horários sobrepostos.
        using (var overlappingClass = await client.PostAsync("/Session/Create", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(classToken.Groups[1].Value),
                ["Description"] = "Aula sobreposta de integração",
                ["TrainerId"] = instructor.Id.ToString(),
                ["CategoryId"] = category.Id.ToString(),
                ["Capacity"] = "5",
                ["StartDate"] = future.AddMinutes(30).ToString("yyyy-MM-ddTHH:mm"),
                ["EndDate"] = future.AddMinutes(90).ToString("yyyy-MM-ddTHH:mm")
            })))
        {
            if (overlappingClass.StatusCode != HttpStatusCode.OK ||
                await attendanceDb.Sessions.AsNoTracking().AnyAsync(x => x.Description == "Aula sobreposta de integração"))
                throw new Exception("O sistema aceitou duas aulas simultâneas para o mesmo professor.");
        }

        // A matrícula vence antes da aula futura: o aluno não pode reservar usando apenas a vigência de hoje.
        var expiringMember = new Member
        {
            Name = "Aluno Matrícula Expirando",
            Email = "expira-" + Guid.NewGuid().ToString("N")[..8] + "@example.com",
            Phone = "519" + Random.Shared.Next(10000000, 99999999).ToString(),
            DateOfBirth = new DateOnly(2001, 1, 1),
            Gender = Gender.Male,
            Photo = "default-avatar.png",
            Address = new Address { BuildingNumber = 30, Street = "Rua Teste", City = "Parobe" },
            HealthRecord = new HealthRecord { Weight = 70m, Height = 1.70m, BloodType = "O+" }
        };
        attendanceDb.Members.Add(expiringMember);
        await attendanceDb.SaveChangesAsync();
        attendanceDb.Memberships.Add(new Membership
        {
            MemberId = expiringMember.Id, PlanId = plan.Id,
            CreatedAt = brazilTime.AddDays(-1), EndDate = newClass.StartDate.AddMinutes(-1)
        });
        await attendanceDb.SaveChangesAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var bookingService = scope.ServiceProvider.GetRequiredService<GymManagementBLL.Services.Interfaces.IBookingService>();
            var accepted = bookingService.CreateNewBooking(new GymManagementBLL.ViewModels.BookingViewModels.CreateBookingViewModel
            {
                MemberId = expiringMember.Id,
                SessionId = newClass.Id
            });
            if (accepted)
                throw new Exception("O sistema aceitou reserva para aula que ocorre depois do vencimento da matrícula.");
        }

        // Confirma política forte do Identity e bloqueio após cinco falhas consecutivas.
        var lockoutEmail = $"lockout-{suffix}@example.com";
        var lockoutPassword = "Gf1!" + Guid.NewGuid().ToString("N");
        using (var scope = factory.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var seedLogger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("RoleSeedIntegration");
            if (!await IdentityDbContextSeeding.SeedRolesAsync(roleManager, seedLogger) ||
                !await IdentityDbContextSeeding.SeedRolesAsync(roleManager, seedLogger))
                throw new Exception("Seed de perfis não é idempotente.");

            var identityPolicy = scope.ServiceProvider.GetRequiredService<IOptions<IdentityOptions>>().Value;
            if (identityPolicy.Password.RequiredLength < 12 || identityPolicy.Password.RequiredUniqueChars < 4 ||
                !identityPolicy.Password.RequireDigit || !identityPolicy.Password.RequireUppercase ||
                !identityPolicy.Password.RequireLowercase || !identityPolicy.Password.RequireNonAlphanumeric ||
                identityPolicy.Lockout.MaxFailedAccessAttempts != 5 ||
                identityPolicy.Lockout.DefaultLockoutTimeSpan != TimeSpan.FromMinutes(15))
                throw new Exception("A política de senha ou bloqueio do Identity está abaixo do padrão esperado.");

            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var account = new ApplicationUser { UserName = lockoutEmail, Email = lockoutEmail, FirstName = "Teste", LastName = "Bloqueio" };
            if (!(await users.CreateAsync(account, lockoutPassword)).Succeeded ||
                !(await users.AddToRoleAsync(account, "Aluno")).Succeeded)
                throw new Exception("Falha ao preparar conta de teste de bloqueio.");
        }
        using (var lockoutClient = factory.CreateClient())
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                using var failedLogin = await lockoutClient.PostAsJsonAsync("/api/auth/login",
                    new { email = lockoutEmail, password = "SenhaIncorreta!123" });
                if (failedLogin.StatusCode != HttpStatusCode.Unauthorized)
                    throw new Exception($"Tentativa incorreta {attempt + 1} retornou HTTP {(int)failedLogin.StatusCode}.");
            }
            using var blockedLogin = await lockoutClient.PostAsJsonAsync("/api/auth/login",
                new { email = lockoutEmail, password = lockoutPassword });
            if (blockedLogin.StatusCode != HttpStatusCode.Unauthorized)
                throw new Exception("Conta não foi bloqueada após cinco tentativas de senha incorreta.");
        }
        Console.WriteLine("OK: política de senha forte e bloqueio após cinco falhas.");

        testEmail = $"app-{suffix}@example.com";
        password = "Gf1!" + Guid.NewGuid().ToString("N");
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var account = new ApplicationUser { UserName = testEmail, Email = testEmail, FirstName = "Aluno", LastName = "Teste" };
            if (!(await users.CreateAsync(account, password)).Succeeded ||
                !(await users.AddToRoleAsync(account, "Aluno")).Succeeded ||
                !(await users.AddClaimAsync(account, new Claim("gymflow:member_id", student.Id.ToString()))).Succeeded)
                throw new Exception("Falha ao preparar a conta de aluno do teste.");
        }

        using var mobile = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        using var login = await mobile.PostAsJsonAsync("/api/auth/login", new { email = testEmail, password });
        login.EnsureSuccessStatusCode();
        using var sessionJson = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        mobile.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", sessionJson.RootElement.GetProperty("token").GetString());

        // Contrato usado pelo app React Native: o aluno vinculado recebe QR de entrada,
        // com imagem PNG, prazo curto e token armazenado somente como hash no SQL.
        using var accessQrResponse = await mobile.PostAsync("/api/access/mine/qr", content: null);
        if (accessQrResponse.StatusCode != HttpStatusCode.OK)
            throw new Exception($"API de QR de entrada falhou: HTTP {(int)accessQrResponse.StatusCode}.");
        using var accessQrJson = JsonDocument.Parse(await accessQrResponse.Content.ReadAsStringAsync());
        var accessQrRoot = accessQrJson.RootElement;
        var qrImage = accessQrRoot.GetProperty("qrImage").GetString();
        var qrLifetime = accessQrRoot.GetProperty("expiresInSeconds").GetInt32();
        if (!accessQrRoot.GetProperty("success").GetBoolean() ||
            qrImage is null || !qrImage.StartsWith("data:image/png;base64,", StringComparison.Ordinal) ||
            qrLifetime is <= 0 or > 90)
            throw new Exception("API de QR de entrada retornou imagem ou validade inválida.");
        attendanceDb.ChangeTracker.Clear();
        if (!await attendanceDb.GymAccessTokens.AsNoTracking().AnyAsync(x =>
                x.MemberId == studentId && x.UsedAtUtc == null && x.ExpiresAtUtc > DateTime.UtcNow))
            throw new Exception("Token de entrada não foi persistido como hash no banco.");
        Console.WriteLine("OK: app recebe QR de entrada PNG, token temporário e persistência segura no SQL.");

        // Cinco emissões por minuto por usuário; a sexta deve ser bloqueada com HTTP 429.
        for (var requestNumber = 2; requestNumber <= 5; requestNumber++)
        {
            using var repeatedQr = await mobile.PostAsync("/api/access/mine/qr", content: null);
            if (repeatedQr.StatusCode != HttpStatusCode.OK)
                throw new Exception($"Emissão QR {requestNumber} foi bloqueada antes do limite.");
        }
        using var throttledQr = await mobile.PostAsync("/api/access/mine/qr", content: null);
        if (throttledQr.StatusCode != HttpStatusCode.TooManyRequests)
            throw new Exception($"Limite de emissão QR não aplicado: HTTP {(int)throttledQr.StatusCode}.");
        Console.WriteLine("OK: emissão abusiva de QR limitada a cinco por minuto por conta.");

        using var classes = await mobile.GetFromJsonAsync<JsonDocument>("/api/sessions")
            ?? throw new Exception("A API não devolveu as aulas.");
        if (!classes.RootElement.GetProperty("sessions").EnumerateArray()
                .Any(x => x.GetProperty("id").GetInt32() == newClass.Id &&
                          x.GetProperty("status").GetString() == "Upcoming"))
            throw new Exception("A aula criada no site não apareceu como agendada no app do aluno.");

        using var reserve = await mobile.PostAsJsonAsync("/api/me/bookings", new { sessionId = newClass.Id });
        reserve.EnsureSuccessStatusCode();
        if (!await attendanceDb.Bookings.AsNoTracking().AnyAsync(b => b.SessionId == newClass.Id && b.MemberId == student.Id))
            throw new Exception("A reserva pelo app não chegou ao banco.");
        using var duplicate = await mobile.PostAsJsonAsync("/api/me/bookings", new { sessionId = newClass.Id });
        if (duplicate.StatusCode != HttpStatusCode.Conflict)
            throw new Exception("A API deve recusar a segunda reserva do mesmo aluno.");
        using var cancel = await mobile.DeleteAsync($"/api/me/bookings/{newClass.Id}");
        cancel.EnsureSuccessStatusCode();
        if (await attendanceDb.Bookings.AsNoTracking().AnyAsync(b => b.SessionId == newClass.Id && b.MemberId == student.Id))
            throw new Exception("A reserva cancelada pelo app continuou no banco.");
        Console.WriteLine("OK: SuperAdmin cadastra aula no MVC, aluno entra com JWT, consulta, reserva e cancela pela API.");
    }
    Console.WriteLine("OK: check-in de aula por QR validado com código temporário, antifraude e gravação SQL.");

    using (var privacyClient = factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    }))
    using (var privacyResponse = await privacyClient.GetAsync("/Home/Privacy"))
    {
        var privacyHtml = await privacyResponse.Content.ReadAsStringAsync();
        if (privacyResponse.StatusCode != HttpStatusCode.OK ||
            !privacyHtml.Contains("[NOME EMPRESARIAL OU RAZÃO SOCIAL DA ACADEMIA]") ||
            privacyHtml.Contains("contato@gymflowacademia.com.br") ||
            privacyHtml.Contains("responsável informado: Esthevan"))
            throw new Exception("A página pública de privacidade não está como modelo seguro ou expõe dados fictícios.");
    }
    Console.WriteLine("OK: política de privacidade acessível anonimamente e sem identidade/contato fictício.");

    // Edição de ficha de treino pela interface MVC, incluindo substituição dos exercícios.
    int workoutId;
    using (var workoutScope = factory.Services.CreateScope())
    {
        var workoutDb = workoutScope.ServiceProvider.GetRequiredService<GymDbContext>();
        var workout = new Workout
        {
            MemberId = studentId,
            Name = "Treino antes da edição",
            Category = "Musculação",
            Letter = "A",
            Exercises = new List<WorkoutExercise>
            {
                new() { Name = "Supino", Sets = 3, Reps = "12", LoadKg = 20m, RestSeconds = 60, SortOrder = 0 }
            }
        };
        workoutDb.Workouts.Add(workout);
        await workoutDb.SaveChangesAsync();
        workoutId = workout.Id;
    }

    using (var editPage = await client.GetAsync($"/WorkoutManagement/Edit/{workoutId}"))
    {
        var editHtml = WebUtility.HtmlDecode(await editPage.Content.ReadAsStringAsync());
        if (editPage.StatusCode != HttpStatusCode.OK ||
            !editHtml.Contains("Treino antes da edição") ||
            !editHtml.Contains("Supino"))
            throw new Exception("A tela de edição da ficha de treino não abriu com os exercícios atuais.");

        var editTokenInput = Regex.Match(editHtml, @"<input(?=[^>]*name=""__RequestVerificationToken"")[^>]*>", RegexOptions.IgnoreCase);
        var editToken = Regex.Match(editTokenInput.Value, @"value=""([^""]+)""", RegexOptions.IgnoreCase);
        if (!editToken.Success) throw new Exception("Tela de edição de treino sem antiforgery.");

        var editForm = new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", WebUtility.HtmlDecode(editToken.Groups[1].Value)),
            new("id", workoutId.ToString()),
            new("memberId", studentId.ToString()),
            new("name", "Treino atualizado"),
            new("category", "Força"),
            new("letter", "B"),
            new("notes", "Ficha revisada no teste"),
            new("exerciseName", "Agachamento"),
            new("sets", "4"),
            new("reps", "10"),
            new("loadKg", "40,5"),
            new("restSeconds", "90"),
            new("exerciseName", "Leg press"),
            new("sets", "3"),
            new("reps", "12"),
            new("loadKg", "80"),
            new("restSeconds", "60")
        };
        using var editReply = await client.PostAsync("/WorkoutManagement/Edit", new FormUrlEncodedContent(editForm));
        if (editReply.StatusCode != HttpStatusCode.Redirect)
            throw new Exception($"POST de edição de treino retornou HTTP {(int)editReply.StatusCode}.");
    }

    using (var verifyWorkoutScope = factory.Services.CreateScope())
    {
        var workoutDb = verifyWorkoutScope.ServiceProvider.GetRequiredService<GymDbContext>();
        var updatedWorkout = await workoutDb.Workouts.AsNoTracking().Include(x => x.Exercises)
            .SingleAsync(x => x.Id == workoutId);
        if (updatedWorkout.Name != "Treino atualizado" || updatedWorkout.Letter != "B" ||
            updatedWorkout.Exercises.Count != 2 ||
            updatedWorkout.Exercises.OrderBy(x => x.SortOrder).First().Name != "Agachamento" ||
            updatedWorkout.Exercises.OrderBy(x => x.SortOrder).First().LoadKg != 40.5m)
            throw new Exception("A edição da ficha ou dos exercícios não foi persistida corretamente.");
    }
    int otherWorkoutId;
    int otherMemberId;
    using (var otherWorkoutScope = factory.Services.CreateScope())
    {
        var workoutDb = otherWorkoutScope.ServiceProvider.GetRequiredService<GymDbContext>();
        otherMemberId = await workoutDb.Members.AsNoTracking()
            .Where(x => x.Email.StartsWith("expira-"))
            .Select(x => x.Id).SingleAsync();
        var otherWorkout = new Workout
        {
            MemberId = otherMemberId,
            Name = "Ficha de outro aluno",
            Exercises = new List<WorkoutExercise>
            {
                new() { Name = "Remada", Sets = 3, Reps = "10", RestSeconds = 60, SortOrder = 0 }
            }
        };
        workoutDb.Workouts.Add(otherWorkout);
        await workoutDb.SaveChangesAsync();
        otherWorkoutId = otherWorkout.Id;
    }

    using var workoutMobile = factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });
    using var workoutLogin = await workoutMobile.PostAsJsonAsync("/api/auth/login",
        new { email = testEmail, password });
    workoutLogin.EnsureSuccessStatusCode();
    using var workoutSession = JsonDocument.Parse(await workoutLogin.Content.ReadAsStringAsync());
    workoutMobile.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
        "Bearer", workoutSession.RootElement.GetProperty("token").GetString());

    using var studentWorkouts = await workoutMobile.GetFromJsonAsync<JsonDocument>("/api/workouts")
        ?? throw new Exception("API não devolveu os treinos do aluno.");
    var visibleWorkouts = studentWorkouts.RootElement.GetProperty("workouts").EnumerateArray().ToList();
    if (!visibleWorkouts.Any(x => x.GetProperty("id").GetInt32() == workoutId) ||
        visibleWorkouts.Any(x => x.GetProperty("id").GetInt32() == otherWorkoutId))
        throw new Exception("A API de treinos não filtrou os dados pelo aluno vinculado.");
    using var crossStudentWorkouts = await workoutMobile.GetFromJsonAsync<JsonDocument>(
        $"/api/workouts?memberId={otherMemberId}")
        ?? throw new Exception("API não devolveu a consulta filtrada de treinos.");
    if (crossStudentWorkouts.RootElement.GetProperty("workouts").GetArrayLength() != 0)
        throw new Exception("Aluno conseguiu consultar treino de outro cadastro.");

    Console.WriteLine("OK: edição MVC de treino, persistência SQL e isolamento de treinos por aluno.");

    // Cancelar deve preservar a linha histórica e aparecer como Cancelada, não como Vencida.
    using (var membershipPage = await client.GetAsync("/Membership/Index"))
    {
        var membershipHtml = await membershipPage.Content.ReadAsStringAsync();
        if (membershipPage.StatusCode != HttpStatusCode.OK)
            throw new Exception("Tela de matrículas não abriu para teste de cancelamento.");
        var membershipCancelTokenInput = Regex.Match(membershipHtml,
            @"<input(?=[^>]*name=""__RequestVerificationToken"")[^>]*>", RegexOptions.IgnoreCase);
        var membershipCancelToken = Regex.Match(membershipCancelTokenInput.Value, @"value=""([^""]+)""", RegexOptions.IgnoreCase);
        if (!membershipCancelToken.Success) throw new Exception("Tela de matrículas sem antiforgery para cancelamento.");
        using var memberLookup = new GymDbContext(options);
        var memberIdToCancel = await memberLookup.Members.AsNoTracking()
            .Where(x => x.Email == formData["Email"]).Select(x => x.Id).SingleAsync();
        using var cancelReply = await client.PostAsync("/Membership/Cancel", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(membershipCancelToken.Groups[1].Value),
                ["id"] = memberIdToCancel.ToString()
            }));
        if (cancelReply.StatusCode != HttpStatusCode.Redirect)
            throw new Exception($"Cancelamento de matrícula falhou com HTTP {(int)cancelReply.StatusCode}.");
    }
    using (var verifyCancellation = new GymDbContext(options))
    {
        var cancelledMembership = await verifyCancellation.Memberships.AsNoTracking()
            .Where(x => x.Member.Email == formData["Email"])
            .OrderByDescending(x => x.CreatedAt).FirstAsync();
        if (!cancelledMembership.UpdatedAt.HasValue || cancelledMembership.EndDate >= BrazilClock.Now)
            throw new Exception("Cancelamento não encerrou a matrícula preservando o histórico.");
    }
    using (var cancelledPage = await client.GetAsync("/Membership/Index"))
    {
        var cancelledMembershipHtml = await cancelledPage.Content.ReadAsStringAsync();
        if (!cancelledMembershipHtml.Contains("Cancelada", StringComparison.Ordinal) ||
            !cancelledMembershipHtml.Contains("cancelada(s)", StringComparison.Ordinal))
            throw new Exception("Resumo de matrículas não separou canceladas de vencidas.");
    }
    Console.WriteLine("OK: cancelamento encerra vigência, preserva histórico e separa canceladas de vencidas.");

    // Testa também telas reais de todos os perfis, sem alterar produção.
    // Cada caso usa uma identidade simulada somente no test host isolado.
    var pageChecks = new (string Role, string Path, HttpStatusCode Status)[]
    {
        ("SuperAdmin", "/Home/Index", HttpStatusCode.OK),
        ("SuperAdmin", "/Member/Index", HttpStatusCode.OK),
        ("SuperAdmin", "/Plan/Index", HttpStatusCode.OK),
        ("SuperAdmin", "/Plan/Create", HttpStatusCode.OK),
        ("SuperAdmin", "/Membership/Index", HttpStatusCode.OK),
        ("SuperAdmin", "/Membership/Create", HttpStatusCode.OK),
        ("SuperAdmin", "/Session/Index", HttpStatusCode.OK),
        ("SuperAdmin", "/Session/Create", HttpStatusCode.OK),
        ("SuperAdmin", "/Trainer/Index", HttpStatusCode.OK),
        ("SuperAdmin", "/Trainer/Create", HttpStatusCode.OK),
        ("SuperAdmin", "/Booking/Index", HttpStatusCode.OK),
        ("SuperAdmin", "/WorkoutManagement/Index", HttpStatusCode.OK),
        ("SuperAdmin", $"/WorkoutManagement/Edit/{workoutId}", HttpStatusCode.OK),
        ("SuperAdmin", "/AdminManagement/Index", HttpStatusCode.OK),
        ("SuperAdmin", "/ClassCheckIn/Index", HttpStatusCode.OK),
        ("SuperAdmin", "/Student/Index", HttpStatusCode.Forbidden),
        ("Admin", "/Member/Create", HttpStatusCode.OK),
        ("Admin", "/AdminManagement/Index", HttpStatusCode.OK),
        ("Admin", $"/WorkoutManagement/Edit/{workoutId}", HttpStatusCode.OK),
        ("Gerente", "/Member/Create", HttpStatusCode.OK),
        ("Gerente", "/Plan/Create", HttpStatusCode.OK),
        ("Gerente", "/Trainer/Index", HttpStatusCode.OK),
        ("Gerente", $"/WorkoutManagement/Edit/{workoutId}", HttpStatusCode.OK),
        ("Gerente", "/AdminManagement/Index", HttpStatusCode.Forbidden),
        ("Recepcionista", "/Member/Create", HttpStatusCode.OK),
        ("Recepcionista", "/Plan/Create", HttpStatusCode.Forbidden),
        ("Recepcionista", "/Membership/Create", HttpStatusCode.OK),
        ("Recepcionista", "/Trainer/Index", HttpStatusCode.Forbidden),
        ("Recepcionista", "/AdminManagement/Index", HttpStatusCode.Forbidden),
        ("Recepcionista", "/WorkoutManagement/Index", HttpStatusCode.Forbidden),
        ("Recepcionista", $"/WorkoutManagement/Edit/{workoutId}", HttpStatusCode.Forbidden),
        ("Instrutor", "/Member/Create", HttpStatusCode.Forbidden),
        ("Instrutor", "/Booking/Index", HttpStatusCode.OK),
        ("Instrutor", "/WorkoutManagement/Index", HttpStatusCode.OK),
        ("Instrutor", $"/WorkoutManagement/Edit/{workoutId}", HttpStatusCode.OK),
        ("Instrutor", "/AdminManagement/Index", HttpStatusCode.Forbidden),
        ("Aluno", "/ClassCheckIn/Index", HttpStatusCode.Forbidden),
        ("Aluno", "/Member/Create", HttpStatusCode.Forbidden),
        ("Aluno", "/Membership/Index", HttpStatusCode.Forbidden),
        ("Aluno", "/AdminManagement/Index", HttpStatusCode.Forbidden),
        ("Aluno", "/WorkoutManagement/Index", HttpStatusCode.Forbidden),
        ("Aluno", $"/WorkoutManagement/Edit/{workoutId}", HttpStatusCode.Forbidden),
        ("Aluno", "/Home/Index", HttpStatusCode.OK),
        ("Aluno", "/Student/Index", HttpStatusCode.OK),
        ("Aluno", "/StudentBooking/Index", HttpStatusCode.OK),
        ("Aluno", "/Plan/Index", HttpStatusCode.OK),
        ("Aluno", "/Session/Index", HttpStatusCode.OK)
    };
    foreach (var check in pageChecks)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, check.Path);
        request.Headers.Add("X-GymFlow-Ci-Role", check.Role);
        using var response = await client.SendAsync(request);
        if (response.StatusCode != check.Status)
            throw new InvalidOperationException(
                $"Falha MVC: perfil {check.Role} GET {check.Path} retornou HTTP {(int)response.StatusCode} em vez de {(int)check.Status}.");
    }
    Console.WriteLine($"OK: {pageChecks.Length} telas/controles de acesso MVC testados em todos os seis perfis.");

}
finally
{
    using var cleanup = new GymDbContext(options);
    cleanup.Database.EnsureDeleted();
    if (Directory.Exists(dataProtectionPath))
    {
        try { Directory.Delete(dataProtectionPath, recursive: true); }
        catch { /* A pasta é temporária; não mascarar a falha principal do teste. */ }
    }
}

sealed class CiAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public CiAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : base(options, logger, encoder) { }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "ci-test-superadmin"),
            new Claim(ClaimTypes.Name, "CI Teste"),
            new Claim(ClaimTypes.Role, Context.Request.Headers.TryGetValue("X-GymFlow-Ci-Role", out var role) && role.Count == 1 ? role.ToString() : "SuperAdmin")
        };
        var identity = new ClaimsIdentity(claims, Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
