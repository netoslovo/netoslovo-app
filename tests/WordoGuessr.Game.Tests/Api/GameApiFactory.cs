using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using FakeItEasy;
using JasperFx.CommandLine;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Wolverine;
using WordoGuessr.API.BuildingBlocks.ObjectStorage;
using WordoGuessr.API.BuildingBlocks.Security.Authorization;
using WordoGuessr.Auth.Domain;
using WordoGuessr.Game.App.Abstractions;
using WordoGuessr.WebAPI;
using WordoGuessr.Words.Contract;

namespace WordoGuessr.Game.Tests.Api;

internal sealed class GameApiFactory : WebApplicationFactory<Program>
{
    private const string CertificatePassword = "game-api-tests";
    private const string EnvironmentName = "IntegrationTests";
    private static readonly Uri _baseAddress = new("https://localhost");
    private static readonly Lock _startLock = new();

    private readonly string _connectionString;
    private readonly string _certificatePath;
    private readonly FakeTimeProvider _clock;
    private readonly GameApiWords _words;
    private Func<CancellationToken, Task>? _beforeGameSave;

    public GameApiFactory(
        string connectionString,
        string certificatePath,
        FakeTimeProvider clock,
        GameApiWords words)
    {
        _connectionString = connectionString;
        _certificatePath = certificatePath;
        _clock = clock;
        _words = words;

        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=GameApiTests", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        File.WriteAllBytes(_certificatePath, certificate.Export(X509ContentType.Pfx, CertificatePassword));
    }

    public GameApiClient CreateGuestClient() => CreateGameClient(new CookieContainer());

    public async Task<GameApiResponse[]> RunWithConcurrentSaves(
        Func<Task<GameApiResponse>> firstRequest,
        Func<Task<GameApiResponse>> secondRequest)
    {
        var bothReadyToSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var savesReady = 0;
        _beforeGameSave = ct =>
        {
            if (Interlocked.Increment(ref savesReady) == 2)
            {
                bothReadyToSave.SetResult();
            }

            return bothReadyToSave.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
        };

        try
        {
            var responses = await Task.WhenAll(firstRequest(), secondRequest());
            bothReadyToSave.Task.IsCompletedSuccessfully.ShouldBeTrue(
                $"Both requests must reach the game save barrier. Save calls observed: {savesReady}.");
            return responses;
        }
        finally
        {
            _beforeGameSave = null;
        }
    }

    public async Task<GameApiClient> CreatePlayerClient(bool isAdmin = false, string? userName = null)
    {
        await using var scope = Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var principalFactory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();
        var options = scope.ServiceProvider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);

        var userId = Guid.NewGuid();
        userName ??= $"Player{userId.ToString("N")[..10]}";
        var user = new ApplicationUser(userId, $"{userName}@example.test", userName, _clock.GetUtcNow());
        var createResult = await userManager.CreateAsync(user);
        createResult.Succeeded.ShouldBeTrue(string.Join(", ", createResult.Errors.Select(error => error.Description)));
        if (isAdmin)
        {
            var roleResult = await userManager.AddToRoleAsync(user, AppRoles.Admin);
            roleResult.Succeeded.ShouldBeTrue(string.Join(", ", roleResult.Errors.Select(error => error.Description)));
        }

        var principal = await principalFactory.CreateAsync(user);
        var now = options.TimeProvider!.GetUtcNow();
        var properties = new AuthenticationProperties
        {
            IssuedUtc = now,
            ExpiresUtc = now.Add(options.ExpireTimeSpan)
        };
        var ticket = new AuthenticationTicket(principal, properties, IdentityConstants.ApplicationScheme);
        var cookies = new CookieContainer();
        cookies.Add(_baseAddress, new Cookie(options.Cookie.Name!, options.TicketDataFormat.Protect(ticket), "/")
        {
            Secure = true,
            HttpOnly = true
        });
        return CreateGameClient(cookies);
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Program reads these settings before Build, so pass them through the entry point arguments.
        builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                [HostDefaults.EnvironmentKey] = EnvironmentName,
                ["ConnectionStrings:PostgreSql"] = _connectionString,
                ["HostingFeatures:EmbeddedMigrations"] = "true",
                ["HostingFeatures:OpenApi"] = "true",
                ["HostingFeatures:WolverineDynamicCodeGeneration"] = "true",
                ["DataProtection:CertificatePath"] = _certificatePath,
                ["DataProtection:CertificatePassword"] = CertificatePassword,
                ["Auth:Otp:Subject"] = "Game API tests",
                ["Auth:OtpCodeHasher:SecretKey"] = "game-api-tests-otp-secret-at-least-32-characters",
                ["Auth:DefaultAdmin:Emails:0"] = "defaultadmin@example.test",
                ["Email:Sender:SmtpServer"] = "localhost",
                ["Email:Sender:SmtpPort"] = "25",
                ["Email:Sender:FromBaseAddress"] = "game",
                ["Email:Sender:FromDomain"] = "example.test",
                ["Email:Sender:FromDisplayName"] = "Game API tests",
                ["ObjectStorage:S3:ServiceUrl"] = "http://localhost",
                ["ObjectStorage:S3:AccessKey"] = "test",
                ["ObjectStorage:S3:SecretKey"] = "test",
                ["ObjectStorage:S3:BucketName"] = "test",
                ["ObjectStorage:S3:Region"] = "us-east-1"
            }));

        lock (_startLock)
        {
            var autoStartHost = JasperFxEnvironment.AutoStartHost;
            try
            {
                JasperFxEnvironment.AutoStartHost = true;
                return base.CreateHost(builder);
            }
            finally
            {
                JasperFxEnvironment.AutoStartHost = autoStartHost;
            }
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(_clock);
            services.RemoveAll<IWordsModule>();
            services.AddSingleton<IWordsModule>(_words);
            services.RemoveAll<IObjectStorage>();
            services.AddSingleton(CreateObjectStorage());
            services.UseWolverineSoloMode();
            services.ConfigureWolverine(options => options.UseRuntimeCompilation());

            var unitOfWorkRegistration = services.Single(service => service.ServiceType == typeof(IGameStoreUnitOfWork));
            services.Replace(ServiceDescriptor.Scoped<IGameStoreUnitOfWork>(provider =>
            {
                var unitOfWork = (IGameStoreUnitOfWork)ActivatorUtilities.CreateInstance(provider, unitOfWorkRegistration.ImplementationType!);
                return new SynchronizedGameUnitOfWork(unitOfWork, ct => _beforeGameSave?.Invoke(ct) ?? Task.CompletedTask);
            }));
        });
    }

    private GameApiClient CreateGameClient(CookieContainer cookies) =>
        new GameApiClient(CreateDefaultClient(_baseAddress, new CookieContainerHandler(cookies)));

    private static IObjectStorage CreateObjectStorage()
    {
        var storage = A.Fake<IObjectStorage>();
        A.CallTo(() => storage.GetAsync(
                A<string>.That.Matches(key => key.EndsWith("/blocked_user_name_words.csv", StringComparison.Ordinal)),
                A<CancellationToken>._))
            .ReturnsLazily(() => CreateCsvDownload("Word\n"));
        A.CallTo(() => storage.GetAsync(
                A<string>.That.Matches(key => key.EndsWith("/user_name_replacements.csv", StringComparison.Ordinal)),
                A<CancellationToken>._))
            .ReturnsLazily(() => CreateCsvDownload("Source,Replacement\n"));
        return storage;
    }

    private static ObjectDownload CreateCsvDownload(string csv)
    {
        var bytes = Encoding.UTF8.GetBytes(csv);
        return new ObjectDownload(new MemoryStream(bytes), "text/csv", bytes.Length);
    }

    private sealed class SynchronizedGameUnitOfWork : IGameStoreUnitOfWork
    {
        private readonly IGameStoreUnitOfWork _unitOfWork;
        private readonly Func<CancellationToken, Task> _beforeSave;

        public SynchronizedGameUnitOfWork(IGameStoreUnitOfWork unitOfWork, Func<CancellationToken, Task> beforeSave)
        {
            _unitOfWork = unitOfWork;
            _beforeSave = beforeSave;
        }

        public async Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            await _beforeSave(cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }
}
