using GymManagementBLL;
using GymManagementPL.Services;
using GymManagementBLL.Services.AttachmentService;
using GymManagementBLL.Services.Classes;
using GymManagementBLL.Services.Interfaces;
using GymManagementDAL.Data.Contexts;
using GymManagementDAL.Data.DataSeed;
using GymManagementDAL.Entities;
using GymManagementDAL.Repositories.Classes;
using GymManagementDAL.Repositories.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

namespace GymManagementPL
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            #region Add services to the container.
            
            // MonsterASP usa hospedagem compartilhada: o key ring padrão pode ser efêmero.
            // A documentação do provedor recomenda a pasta privada ao lado de wwwroot,
            // preservada entre publicações e inacessível pela web.
            var keyDirectory = builder.Configuration["DataProtection:KeysDirectory"];
            if (string.IsNullOrWhiteSpace(keyDirectory) && builder.Environment.IsProduction())
            {
                keyDirectory = Path.GetFullPath(Path.Combine(
                    builder.Environment.ContentRootPath, "..", "private", "keys"));
            }

            var dataProtection = builder.Services.AddDataProtection()
                .SetApplicationName("GymFlow");
            if (!string.IsNullOrWhiteSpace(keyDirectory))
            {
                if (!Path.IsPathFullyQualified(keyDirectory))
                    throw new InvalidOperationException(
                        "DataProtection__KeysDirectory precisa apontar para um diretório absoluto e privado.");

                var keyFolder = new DirectoryInfo(Path.GetFullPath(keyDirectory));
                keyDirectory = keyFolder.FullName;
                var protectedRoots = new[]
                {
                    builder.Environment.WebRootPath,
                    builder.Environment.ContentRootPath
                };
                var fullKeyPath = keyFolder.FullName;
                var pathComparison = OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;
                foreach (var protectedRoot in protectedRoots.Where(path => !string.IsNullOrWhiteSpace(path)))
                {
                    var root = Path.GetFullPath(protectedRoot!)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    var rootPrefix = root + Path.DirectorySeparatorChar;
                    if (string.Equals(fullKeyPath, root, pathComparison) ||
                        fullKeyPath.StartsWith(rootPrefix, pathComparison))
                        throw new InvalidOperationException(
                            "O diretório de Data Protection precisa ficar fora de wwwroot e ContentRootPath.");
                }

                keyFolder.Create();

                // Falhar no startup se o AppPool não puder gravar; não descobrir isso
                // somente depois de um login ou POST com antiforgery.
                var writeProbe = Path.Combine(keyFolder.FullName, $".gymflow-write-{Guid.NewGuid():N}.tmp");
                using (File.Create(writeProbe)) { }
                File.Delete(writeProbe);

                dataProtection
                    .PersistKeysToFileSystem(keyFolder)
                    .SetDefaultKeyLifetime(TimeSpan.FromDays(90));
                // Não usar DPAPI no MonsterASP: o AppPool compartilhado não tem perfil
                // Windows disponível. A pasta privada do provedor é o limite de acesso.
            }

            builder.Services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.OnRejected = async (context, cancellationToken) =>
                {
                    context.HttpContext.Response.ContentType = "application/json";
                    await context.HttpContext.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        message = "Muitas tentativas. Aguarde antes de tentar novamente."
                    }, cancellationToken);
                };

                options.AddPolicy("auth-login", context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 10,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0,
                            AutoReplenishment = true
                        }));

                options.AddPolicy("public-register", context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 3,
                            Window = TimeSpan.FromHours(1),
                            QueueLimit = 0,
                            AutoReplenishment = true
                        }));

                // Evita emissão abusiva de QR, que invalida o código anterior do mesmo aluno.
                // O middleware roda após autenticação para particionar por usuário, não só por IP.
                options.AddPolicy("access-qr", context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        context.User.FindFirstValue(ClaimTypes.NameIdentifier)
                            ?? context.Connection.RemoteIpAddress?.ToString()
                            ?? "unknown",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 5,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0,
                            AutoReplenishment = true
                        }));
            });

            builder.Services.AddControllersWithViews();
            // Exibição e validação numérica padronizadas para o Brasil.
            var brazilCulture = CultureInfo.GetCultureInfo("pt-BR");
            CultureInfo.DefaultThreadCurrentCulture = brazilCulture;
            CultureInfo.DefaultThreadCurrentUICulture = brazilCulture;
            builder.Services.Configure<Microsoft.AspNetCore.Builder.RequestLocalizationOptions>(options =>
            {
                options.DefaultRequestCulture = new Microsoft.AspNetCore.Localization.RequestCulture(brazilCulture);
                options.SupportedCultures = new[] { brazilCulture };
                options.SupportedUICultures = new[] { brazilCulture };
            });
            builder.Services.AddDbContext<GymDbContext>(options =>
            {
                options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection"));
            });
            builder.Services.AddScoped<ClassAttendanceService>();
            builder.Services.AddScoped<GymAccessService>();
            builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
            builder.Services.AddScoped<ISessionRepository, SessionRepository>();
            builder.Services.AddScoped<IAnalyticsService, AnalyticsService>();
            builder.Services.AddScoped<IMemberService, MemberService>();
            builder.Services.AddScoped<ITrainerService, TrainerService>();
            builder.Services.AddScoped<IPlanService, PlanService>();
            builder.Services.AddScoped<ISessionService, SessionService>();
            builder.Services.AddScoped<IAttachmentService, AttachmentService>();
            builder.Services.AddScoped<IAccountService, AccountService>();
            builder.Services.AddScoped<IMembershipRepository, MembershipRepository>();
            builder.Services.AddScoped<IMembershipService, MembershipService>();
            builder.Services.AddScoped<IBookingRepository, BookingRepository>();
            builder.Services.AddScoped<IBookingService, BookingService>();
            builder.Services.AddScoped<IAdminService, AdminService>();
            // Mapster é distribuído sob licença MIT e não exige chave comercial.
            // Validamos as configurações no startup para falhar cedo se houver mapeamento inválido.
            var mapsterConfig = new Mapster.TypeAdapterConfig();
            new MappingProfiles().Register(mapsterConfig);
            mapsterConfig.Compile();
            builder.Services.AddSingleton(mapsterConfig);
            builder.Services.AddSingleton<MapsterMapper.IMapper>(
                new MapsterMapper.Mapper(mapsterConfig));
            builder.Services.AddIdentity<ApplicationUser, IdentityRole>(Config =>
            {
                Config.User.RequireUniqueEmail = true;
                Config.Password.RequiredLength = 12;
                Config.Password.RequiredUniqueChars = 4;
                Config.Password.RequireDigit = true;
                Config.Password.RequireLowercase = true;
                Config.Password.RequireUppercase = true;
                Config.Password.RequireNonAlphanumeric = true;
                Config.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                Config.Lockout.MaxFailedAccessAttempts = 5;
                Config.Lockout.AllowedForNewUsers = true;
            }).AddEntityFrameworkStores<GymDbContext>()
            .AddDefaultTokenProviders();
            builder.Services.ConfigureApplicationCookie(options =>
            {
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = builder.Environment.IsProduction()
                    ? CookieSecurePolicy.Always
                    : CookieSecurePolicy.SameAsRequest;
                options.Cookie.SameSite = SameSiteMode.Lax;
            });

            builder.Services.AddAntiforgery(options =>
            {
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = builder.Environment.IsProduction()
                    ? CookieSecurePolicy.Always
                    : CookieSecurePolicy.SameAsRequest;
                options.Cookie.SameSite = SameSiteMode.Lax;
            });


            // JWT para o aplicativo mobile. Configure Jwt__Key como variável de ambiente.
            var jwtKey = builder.Configuration["Jwt:Key"];
            var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "GymFlow";
            var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "GymFlow.Mobile";

            builder.Services.AddAuthentication()
                .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = string.IsNullOrWhiteSpace(jwtKey)
                            ? null
                            : new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                        ValidateIssuer = true,
                        ValidIssuer = jwtIssuer,
                        ValidateAudience = true,
                        ValidAudience = jwtAudience,
                        ValidateLifetime = true,
                        ClockSkew = TimeSpan.FromMinutes(1),
                        RoleClaimType = System.Security.Claims.ClaimTypes.Role,
                        NameClaimType = System.Security.Claims.ClaimTypes.Name
                    };
                    // Tokens carregam papéis/vínculos do momento do login. Após revogação,
                    // a API deve exigir novo login, sem aceitar direitos antigos por 8 horas.
                    options.Events = new JwtBearerEvents
                    {
                        OnTokenValidated = async context =>
                        {
                            var principal = context.Principal;
                            var userId = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                            if (principal is null || string.IsNullOrWhiteSpace(userId))
                            {
                                context.Fail("Sessão inválida.");
                                return;
                            }

                            var userManager = context.HttpContext.RequestServices
                                .GetRequiredService<UserManager<ApplicationUser>>();
                            var currentUser = await userManager.FindByIdAsync(userId);
                            if (currentUser is null || await userManager.IsLockedOutAsync(currentUser))
                            {
                                context.Fail("Conta indisponível. Faça login novamente.");
                                return;
                            }

                            var tokenRoles = principal.FindAll(ClaimTypes.Role)
                                .Select(claim => claim.Value)
                                .ToHashSet(StringComparer.OrdinalIgnoreCase);
                            var currentRoles = (await userManager.GetRolesAsync(currentUser))
                                .ToHashSet(StringComparer.OrdinalIgnoreCase);

                            var tokenMembers = principal.FindAll("gymflow:member_id")
                                .Select(claim => claim.Value)
                                .ToHashSet(StringComparer.Ordinal);
                            var currentMembers = (await userManager.GetClaimsAsync(currentUser))
                                .Where(claim => claim.Type == "gymflow:member_id")
                                .Select(claim => claim.Value)
                                .ToHashSet(StringComparer.Ordinal);

                            if (!tokenRoles.SetEquals(currentRoles) ||
                                !tokenMembers.SetEquals(currentMembers))
                            {
                                context.Fail("As permissões da conta foram alteradas. Entre novamente.");
                            }
                        }
                    };
                });

            //builder.Services.ConfigureApplicationCookie(opt =>
            //{
            //    opt.LoginPath = "/Account/Login";
            //    opt.AccessDeniedPath = "/Account/AccessDenied";
            //});

            #endregion

            var app = builder.Build();

            // Gera/abre o key ring antes de aceitar tráfego. Isso detecta no startup
            // falhas de escrita/leitura na pasta privada persistente do provedor.
            var startupProtector = app.Services.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("GymFlow.StartupProbe");
            const string persistedKeyRingMarker = "GymFlow.DataProtection.KeyRing.Persistent.v1";
            if (!string.IsNullOrWhiteSpace(keyDirectory))
            {
                // O marcador protegido sobrevive a reciclagens. Se o key ring desaparecer,
                // não iniciar silenciosamente com chaves novas e invalidar cookies existentes.
                var markerPath = Path.Combine(keyDirectory, ".gymflow-data-protection-probe");
                if (File.Exists(markerPath))
                {
                    string recoveredMarker;
                    try
                    {
                        recoveredMarker = startupProtector.Unprotect(File.ReadAllText(markerPath));
                    }
                    catch (Exception exception)
                    {
                        throw new InvalidOperationException(
                            "O key ring persistido não conseguiu abrir o marcador anterior. Preserve as chaves existentes.",
                            exception);
                    }
                    if (recoveredMarker != persistedKeyRingMarker)
                        throw new InvalidOperationException("O marcador do key ring Data Protection não corresponde.");
                }
                else
                {
                    File.WriteAllText(markerPath, startupProtector.Protect(persistedKeyRingMarker));
                }
            }
            else
            {
                var startupProbe = Guid.NewGuid().ToString("N");
                var protectedProbe = startupProtector.Protect(startupProbe);
                if (startupProtector.Unprotect(protectedProbe) != startupProbe)
                    throw new InvalidOperationException("O key ring de Data Protection não passou no teste de leitura.");
            }

            #region DataSeed

            using (var scope = app.Services.CreateScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<GymDbContext>();
                var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

                // Production schema changes require an explicit deployment opt-in.
                // Back up the SQL Server database before setting Database__ApplyMigrations=true.
                var applyMigrations = app.Environment.IsDevelopment() ||
                    app.Configuration.GetValue<bool>("Database:ApplyMigrations");
                if (applyMigrations)
                    await dbContext.Database.MigrateAsync();

                // Dados de exemplo (planos/categorias) apenas no desenvolvimento.
                // Produção mantém os cadastros reais e nunca cria contas com senhas fixas.
                if (app.Environment.IsDevelopment())
                    GymDataSeeding.SeedData(dbContext);

                if (!await IdentityDbContextSeeding.SeedRolesAsync(roleManager, app.Logger))
                    throw new InvalidOperationException("Não foi possível inicializar os perfis do GymFlow.");
            }

            #endregion

             
            #region Configure the HTTP request pipeline.

            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Home/Error");
                // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
                app.UseHsts();
            }

            app.Use(async (context, next) =>
            {
                context.Response.OnStarting(() =>
                {
                    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                    context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
                    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                    // A câmera permanece disponível na própria origem para o leitor de QR Code.
                    context.Response.Headers["Permissions-Policy"] = "camera=(self), microphone=(), geolocation=()";
                    return Task.CompletedTask;
                });

                await next();
            });

            app.UseRequestLocalization();
            app.UseHttpsRedirection();
            app.UseStaticFiles();
            app.UseRouting();
            app.UseAuthentication();
            // Executar após autenticação para que limites por usuário usem o ID do JWT.
            app.UseRateLimiter();
            app.UseAuthorization();

            // Diagnóstico público limitado: nenhum dado do banco, chave ou conta é exposto.
            // O marcador de revisão ajuda a confirmar se a nova publicação chegou ao servidor.
            app.MapGet("/api/health", async (GymDbContext db, CancellationToken cancellationToken) =>
            {
                bool databaseOk;
                try
                {
                    databaseOk = await db.Database.CanConnectAsync(cancellationToken);
                }
                catch
                {
                    databaseOk = false;
                }

                bool? dataProtectionKeysPersisted = app.Environment.IsProduction()
                    ? !string.IsNullOrWhiteSpace(keyDirectory) &&
                      Directory.Exists(keyDirectory) &&
                      Directory.EnumerateFiles(keyDirectory, "key-*.xml").Any() &&
                      File.Exists(Path.Combine(keyDirectory, ".gymflow-data-protection-probe"))
                    : null;
                var operational = databaseOk && dataProtectionKeysPersisted != false;
                return Results.Json(new
                {
                    application = "GymFlow",
                    status = operational ? "ok" : "unavailable",
                    revision = "20261210-release-7",
                    dataProtectionKeysPersisted
                }, statusCode: operational ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
            }).AllowAnonymous();

            app.MapStaticAssets();
            app.MapControllers();
            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Account}/{action=Login}/{id?}")
                .WithStaticAssets();

            #endregion

            app.Run();
        }
    }
}
