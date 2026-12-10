using GymManagementDAL.Data.Contexts;
using GymManagementDAL.Entities;
using GymManagementPL.Services;
using GymManagementDAL.Entities.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

var connection = Environment.GetEnvironmentVariable("GYMFLOW_TEST_SQL");
if (string.IsNullOrWhiteSpace(connection) || !connection.Contains("Database=GymFlowIntegration", StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Informe somente uma conexão SQL de teste com Database=GymFlowIntegration. Nunca utilize produção.");

const string priorMigration = "20261117180000_AddStudentWorkouts";
const string physicalAccessMigration = "20261207193000_AddGymPhysicalAccess";
var options = new DbContextOptionsBuilder<GymDbContext>()
    .UseSqlServer(connection, sql => sql.EnableRetryOnFailure(3))
    .Options;

// O banco é criado e apagado exclusivamente no SQL Server efêmero deste workflow.
using (var db = new GymDbContext(options))
{
    Exception? last = null;
    var created = false;
    for (var attempt = 0; attempt < 20 && !created; attempt++)
    {
        try
        {
            db.GetService<IMigrator>().Migrate(priorMigration);
            created = true;
        }
        catch (Exception ex)
        {
            last = ex;
            Thread.Sleep(TimeSpan.FromSeconds(3));
        }
    }
    if (!created) throw new Exception("SQL Server de testes indisponível.", last);
}

try
{
    int memberId;
    int planId;
    using (var db = new GymDbContext(options))
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var member = new Member
        {
            Name = "Aluno Integração",
            Email = $"teste-{suffix}@exemplo.com",
            Phone = "51987654321",
            DateOfBirth = new DateOnly(2000, 1, 1),
            Gender = Gender.Male,
            Photo = "default-avatar.png",
            Address = new Address { BuildingNumber = 123, Street = "Rua Teste", City = "Parobé" },
            HealthRecord = new HealthRecord { Weight = 76.5m, Height = 1.76m, BloodType = "O+" }
        };
        var plan = new Plan
        {
            Name = "Plano de integração",
            Description = "Testes automatizados",
            DurationDays = 30,
            Price = 99m,
            IsActive = true
        };
        db.Members.Add(member);
        db.Plans.Add(plan);
        db.SaveChanges();
        memberId = member.Id;
        planId = plan.Id;
        if (memberId <= 0 || planId <= 0)
            throw new Exception("IDs de aluno/plano não foram persistidos.");

        // Use o mesmo relógio civil do domínio (Brasília), nunca DateTime.Today do runner UTC.
        var nowLocal = GymManagementDAL.Utilities.BrazilClock.Now;
        var entityCreatedAt = new Member().CreatedAt;
        if (Math.Abs((entityCreatedAt - nowLocal).TotalSeconds) > 5)
            throw new Exception("Entidades novas devem usar o relógio civil de Brasília.");
        var oldStart = nowLocal.AddDays(-60);
        var oldEnd = oldStart.AddDays(30);
        db.Database.ExecuteSqlInterpolated($"""
            INSERT INTO Memberships (MemberId, PlanId, StartDate, EndDate)
            VALUES ({memberId}, {planId}, {oldStart}, {oldEnd})
            """);
        var sql = db.GetService<IMigrator>().GenerateScript(priorMigration, physicalAccessMigration,
            MigrationsSqlGenerationOptions.Idempotent);
        var batches = System.Text.RegularExpressions.Regex.Split(sql, @"(?im)^\s*GO\s*$");
        db.Database.OpenConnection();
        try
        {
            // Executa o mesmo script publicado no artefato, inclusive uma segunda vez.
            for (var execution = 0; execution < 2; execution++)
                foreach (var batch in batches.Where(batch => !string.IsNullOrWhiteSpace(batch)))
                    db.Database.ExecuteSqlRaw(batch);
        }
        finally
        {
            db.Database.CloseConnection();
        }
        var scriptPath = Environment.GetEnvironmentVariable("GYMFLOW_RENEWAL_SQL");
        if (!string.IsNullOrWhiteSpace(scriptPath))
            File.WriteAllText(scriptPath, sql);
        var oldMembership = db.Memberships.AsNoTracking()
            .Single(x => x.MemberId == memberId && x.PlanId == planId);
        if (oldMembership.Id <= 0 || oldMembership.CreatedAt != oldStart || oldMembership.EndDate != oldEnd)
            throw new Exception("A migração alterou os dados da matrícula antiga.");

        db.Memberships.Add(new Membership
        {
            MemberId = memberId,
            PlanId = planId,
            CreatedAt = nowLocal,
            EndDate = nowLocal.AddDays(30)
        });
        // Confirma que a migration permite as categorias oficiais com mais de 20 caracteres.
        db.Categories.Add(new Category { CategoryName = "Treinamento funcional" });
        db.GymAccessTokens.Add(new GymAccessToken
        {
            MemberId = memberId,
            TokenHash = new string('A', 64),
            CreatedAt = DateTime.Now,
            ExpiresAtUtc = DateTime.UtcNow.AddMinutes(1)
        });
        db.Workouts.Add(new Workout
        {
            MemberId = memberId,
            Name = "Treino A",
            Category = "Musculação",
            Letter = "A",
            Exercises = new List<WorkoutExercise>
            {
                new() { Name = "Agachamento", Sets = 3, Reps = "12", RestSeconds = 60, SortOrder = 0 }
            }
        });
        db.SaveChanges();

        var activeMembership = db.Memberships.Local.Single(x =>
            x.MemberId == memberId && x.PlanId == planId && x.CreatedAt == nowLocal);
        if (activeMembership.Status != "Active" ||
            new Membership { CreatedAt = nowLocal.AddDays(2), EndDate = nowLocal.AddDays(32) }.Status != "Scheduled" ||
            new Membership { CreatedAt = nowLocal.AddDays(-60), EndDate = nowLocal.AddDays(-30) }.Status != "Expired")
            throw new Exception("Status de matrícula ativa/agendada/vencida divergiu do relógio de Brasília.");

        // Exercita o fluxo real de entrada: QR anterior invalidado, QR atual aceito uma vez e replay negado.
        var accessService = new GymAccessService(db);
        var firstQr = accessService.IssueAsync(memberId).GetAwaiter().GetResult();
        var currentQr = accessService.IssueAsync(memberId).GetAwaiter().GetResult();
        if (!firstQr.Success || !currentQr.Success || string.IsNullOrWhiteSpace(firstQr.Token) ||
            string.IsNullOrWhiteSpace(currentQr.Token))
            throw new Exception("Não foi possível emitir QR temporário para aluno com matrícula vigente.");

        var superseded = accessService.ValidateAsync(firstQr.Token, "integration-staff").GetAwaiter().GetResult();
        var granted = accessService.ValidateAsync(currentQr.Token, "integration-staff").GetAwaiter().GetResult();
        var replay = accessService.ValidateAsync(currentQr.Token, "integration-staff").GetAwaiter().GetResult();
        var noMembership = accessService.IssueAsync(int.MaxValue).GetAwaiter().GetResult();
        if (superseded.Success || !granted.Success || replay.Success || noMembership.Success ||
            db.GymAccessLogs.Count(x => x.MemberId == memberId) != 3)
            throw new Exception("Falha na validação de matrícula, uso único ou auditoria do QR de entrada.");

        // Duas emissões simultâneas devem deixar somente um QR válido para o aluno.
        var concurrentIssues = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            await using var concurrentDb = new GymDbContext(options);
            return await new GymAccessService(concurrentDb).IssueAsync(memberId);
        }));
        if (concurrentIssues.Any(x => !x.Success || string.IsNullOrWhiteSpace(x.Token)))
            throw new Exception("Falha ao emitir QR em requisições concorrentes.");
        var concurrentValidations = await Task.WhenAll(concurrentIssues.Select(async issue =>
        {
            await using var validationDb = new GymDbContext(options);
            return await new GymAccessService(validationDb).ValidateAsync(issue.Token, "integration-staff");
        }));
        if (concurrentValidations.Count(x => x.Success) != 1)
            throw new Exception("Mais de um QR simultâneo foi aceito para o mesmo aluno.");
        if (db.GymAccessLogs.Count(x => x.MemberId == memberId) != 5)
            throw new Exception("A emissão concorrente de QR não registrou todas as tentativas de acesso.");
    }

    using (var verify = new GymDbContext(options))
    {
        var member = verify.Members.AsNoTracking().Include(x => x.HealthRecord).SingleOrDefault(x => x.Id == memberId);
        var enrollments = verify.Memberships.AsNoTracking().Where(x => x.MemberId == memberId && x.PlanId == planId)
            .OrderBy(x => x.CreatedAt).ToList();
        var workout = verify.Workouts.AsNoTracking().Include(x => x.Exercises).SingleOrDefault(x => x.MemberId == memberId);
        var plan = verify.Plans.AsNoTracking().SingleOrDefault(x => x.Id == planId);
        var longCategory = verify.Categories.AsNoTracking()
            .SingleOrDefault(x => x.CategoryName == "Treinamento funcional");
        var accessToken = verify.GymAccessTokens.AsNoTracking().Where(x => x.MemberId == memberId).OrderByDescending(x => x.Id).FirstOrDefault();
        var accessLogs = verify.GymAccessLogs.AsNoTracking().Where(x => x.MemberId == memberId).ToList();

        if (member is null || member.HealthRecord?.BloodType != "O+" ||
            longCategory is null || longCategory.CategoryName.Length <= 20 || accessToken is null || accessToken.UsedAtUtc is null || accessToken.AccessGranted != true || accessLogs.Count != 5 || !accessLogs.Any(x => x.AccessGranted) || !accessLogs.Any(x => !x.AccessGranted) ||
            enrollments.Count != 2 || enrollments[0].Id == enrollments[1].Id || plan is null || !plan.IsActive ||
            workout is null || workout.Exercises.Count != 1)
            throw new Exception("Falha de gravação ou leitura de aluno, saúde, plano, matrícula ou treino.");

        Console.WriteLine("SQL Server: migração a partir do esquema anterior preservou a matrícula vencida e aceitou a renovação do mesmo plano.");
        Console.WriteLine("SQL Server: aluno, ficha de saúde, plano, matrícula, treino e auditoria de acesso e concorrência de QR validadas em conexões independentes.");
    }
}
finally
{
    using var cleanup = new GymDbContext(options);
    cleanup.Database.EnsureDeleted();
}
