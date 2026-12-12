using System.Diagnostics.CodeAnalysis;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using WordoGuessr.Common.Domain.ValueObjects;
using WordoGuessr.Game.Domain;
using WordoGuessr.Game.Infra;
using WordoGuessr.Testing.Common.PostgreSql;
using Xunit;
using static WordoGuessr.Game.Tests.Api.GameApiRoutes;

namespace WordoGuessr.Game.Tests.Api;

[SuppressMessage("Maintainability", "CA1515", Justification = "Public xUnit test classes inherit this fixture.")]
public abstract class GameApiTest : IAsyncLifetime
{
    protected const string SecretWord = "яблоко";
    protected const string FirstGuess = "банан";
    protected static readonly DateOnly Today = new(2026, 10, 1);
    protected FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 10, 1, 18, 59, 0, TimeSpan.Zero));
    private protected GameApiWords Words { get; } = new();
    private protected IServiceProvider Services => _factory!.Services;

    private readonly PostgreSqlAssemblyFixture _postgres;
    private PostgreSqlFixtureConnection? _database;
    private DirectoryInfo? _certificateDirectory;
    private GameApiFactory? _factory;
    private long _lastSourceId;

    protected GameApiTest(PostgreSqlAssemblyFixture postgres)
    {
        _postgres = postgres;
    }

    public async ValueTask InitializeAsync()
    {
        _database = await _postgres.GetConnectionFromPool();
        try
        {
            _certificateDirectory = Directory.CreateTempSubdirectory("wordoguessr-game-api-");
            _factory = new GameApiFactory(
                _database.ConnectionString,
                Path.Combine(_certificateDirectory.FullName, "dataprotection.pfx"),
                Clock,
                Words);

            _ = _factory.Server;
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            var factory = _factory;
            if (factory is not null)
            {
                _factory = null;
                await factory.DisposeAsync();
            }
        }
        finally
        {
            try
            {
                _database?.Dispose();
                _database = null;
            }
            finally
            {
                _certificateDirectory?.Delete(recursive: true);
                _certificateDirectory = null;
            }
        }
    }

    private protected GameApiClient CreateGuestClient() => _factory!.CreateGuestClient();

    private protected Task<GameApiClient> CreatePlayerClient(string? userName = null) =>
        _factory!.CreatePlayerClient(userName: userName);

    private protected Task<GameApiClient> CreateAdminClient() => _factory!.CreatePlayerClient(isAdmin: true);

    private protected static async Task<Guid> StartArcadeGame(GameApiClient player, string difficultyCode)
    {
        var response = await player.SendAsync(CreateArcade, body: new { difficultyCode });
        return response.ShouldBeOk<GameIdDto>().Id;
    }

    private protected Task<GameApiResponse[]> RunWithConcurrentSaves(
        Func<Task<GameApiResponse>> firstRequest,
        Func<Task<GameApiResponse>> secondRequest) =>
        _factory!.RunWithConcurrentSaves(firstRequest, secondRequest);

    protected async Task<long> AddSource(string word, string difficultyCode = "easy", params int[] versions)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var id = Interlocked.Increment(ref _lastSourceId);
        var difficulty = Difficulty.FromCode(difficultyCode);
        var wordsVersions = versions.Length == 0 ? [1] : versions;

        db.GameSources.Add(new GameSource(id, Word.Create(word)));
        db.VersionedGameSources.AddRange(wordsVersions.Select(version => new VersionedGameSource(id, version, difficulty, 42)));
        await db.SaveChangesAsync(ct);
        return id;
    }

    private protected async Task<long> ScheduleDailyWord(GameApiClient admin, DateOnly day, string word)
    {
        var sourceId = await AddSource(word);
        (await admin.SendAsync(ReviewSource(sourceId), body: new { approved = true }))
            .ShouldHaveStatus(HttpStatusCode.OK);
        (await admin.SendAsync(AssignSource(day, sourceId))).ShouldHaveStatus(HttpStatusCode.OK);
        return sourceId;
    }
}
