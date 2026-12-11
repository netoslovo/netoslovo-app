using System.Diagnostics;
using System.Net;
using Shouldly;
using Wolverine;
using Wolverine.Tracking;
using WordoGuessr.Game.Domain.SingleGameEvents;
using WordoGuessr.Testing.Common.PostgreSql;
using Xunit;
using static WordoGuessr.Game.Tests.Api.GameApiRoutes;

namespace WordoGuessr.Game.Tests.Api;

public sealed class GameStatisticsApiTests : GameApiTest
{
    public GameStatisticsApiTests(PostgreSqlAssemblyFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task GetDailyPlayerStats_WithoutGame_ShouldReturnNotFound()
    {
        // ARRANGE
        using var admin = await CreateAdminClient();
        await ScheduleDailyWord(admin, Today, SecretWord);
        using var player = CreateGuestClient();

        // ACT
        var response = await player.SendAsync(DailyPlayerStats(Today));

        // ASSERT
        response.ShouldBeProblem(HttpStatusCode.NotFound, "GameNotFound");
    }

    [Fact]
    public async Task GetDailyStats_WithNineWinsAndSurrender_ShouldHideMedians()
    {
        // ARRANGE
        using var admin = await CreateAdminClient();
        await ScheduleDailyWord(admin, Today, SecretWord);
        await RecordNineDailyWins(Today);
        await SurrenderDailyGameAndWaitForProjection(Today);
        using var player = CreateGuestClient();

        // ACT
        var response = (await player.SendAsync(DailyStats(Today))).ShouldBeOk<DailyStatsResponse>();

        // ASSERT
        response.Stats.ShouldBeNull();
    }

    [Fact]
    public async Task GetDailyStats_WithTenWinsAndSurrender_ShouldShowStatsBasedOnWins()
    {
        // ARRANGE
        var day = Today;
        using var admin = await CreateAdminClient();
        await ScheduleDailyWord(admin, day, SecretWord);
        await RecordNineDailyWins(day);
        await SurrenderDailyGameAndWaitForProjection(day);
        using var lastPlayer = CreateGuestClient();
        var lastGameId = await StartDailyGameForDay(lastPlayer, day);
        (await lastPlayer.SendAsync(WordLength(lastGameId))).ShouldHaveStatus(HttpStatusCode.OK);
        await GuessWord(lastPlayer, lastGameId, FirstGuess, "NotGuessed");
        Clock.Advance(TimeSpan.FromSeconds(3));
        await GuessWord(lastPlayer, lastGameId, SecretWord, "Guessed");

        // ACT
        var personal = await ReadPlayerStats(lastPlayer, day);
        var aggregate = await ReadEventually<DailyStatsResponse>(
            () => lastPlayer.SendAsync(DailyStats(day)),
            response => response.Stats is not null);

        // ASSERT
        personal.Score.ShouldBe(22);
        personal.AttemptsCount.ShouldBe(2);
        personal.Duration.ShouldBe("00:00:03");
        personal.ScoreBetterThanPercent.ShouldBe(0);
        personal.AttemptsCountBetterThanPercent.ShouldBe(55);
        personal.DurationBetterThanPercent.ShouldBe(55);

        var stats = aggregate.Stats.ShouldNotBeNull();
        stats.MedianScore.ShouldBe(3);
        stats.MedianAttempts.ShouldBe(2);
        stats.MedianDuration.ShouldBe("00:00:06");
    }

    [Fact]
    public async Task GetPlayerStreak_WhenWinIsLate_ShouldNotStartStreak()
    {
        // ARRANGE
        var yesterday = Today.AddDays(-1);
        const string yesterdayWord = "груша";
        using var admin = await CreateAdminClient();
        await ScheduleDailyWord(admin, yesterday, yesterdayWord);
        using var player = await CreatePlayerClient();
        await WinDailyGameForDay(player, yesterday, yesterdayWord);
        await ReadPlayerStats(player, yesterday);

        // ACT
        var afterLateWin = (await player.SendAsync(PlayerStreak)).ShouldBeOk<PlayerStreakDto>();

        // ASSERT
        afterLateWin.Streak.ShouldBe(0);
    }

    [Fact]
    public async Task GetCurrentStreakTop_AfterConsecutiveOnTimeWins_ShouldRankPlayer()
    {
        // ARRANGE
        const string playerName = "StreakPlayer";
        using var player = await CreatePlayerClient(playerName);
        await RecordTwoOnTimeDailyWins(player);

        // ACT
        var currentTop = (await player.SendAsync(CurrentStreakTop, "?topN=10")).ShouldBeOk<StreakTopDto>();

        // ASSERT
        currentTop.CurrentPlayerTopInfo.Place.ShouldBe(1);
        var entry = currentTop.Top.ShouldHaveSingleItem();
        entry.PlayerName.ShouldBe(playerName);
        entry.Streak.ShouldBe(2);
    }

    [Fact]
    public async Task GetDailyStreaks_AfterGap_ShouldKeepOnlyLongestStreak()
    {
        // ARRANGE
        using var player = await CreatePlayerClient();
        await RecordTwoOnTimeDailyWins(player);
        Clock.Advance(TimeSpan.FromDays(2));

        // ACT
        var afterGap = (await player.SendAsync(PlayerStreak)).ShouldBeOk<PlayerStreakDto>();
        var currentTopAfterGap = (await player.SendAsync(CurrentStreakTop, "?topN=10")).ShouldBeOk<StreakTopDto>();
        var longestTop = (await player.SendAsync(LongestStreakTop, "?topN=10")).ShouldBeOk<StreakTopDto>();

        // ASSERT
        afterGap.Streak.ShouldBe(0);
        currentTopAfterGap.Top.ShouldBeEmpty();
        longestTop.Top.ShouldHaveSingleItem().Streak.ShouldBe(2);
    }

    [Fact]
    public async Task GetArcadeTop_ShouldRankCompletedWinsForRequestedDifficulty()
    {
        // ARRANGE
        await AddSource(SecretWord);
        using var winner = await CreatePlayerClient("ArcadeWinner");
        using var runnerUp = await CreatePlayerClient("ArcadeRunnerUp");
        const string easyTop = "?difficultyCode=easy&topN=10";
        var empty = (await runnerUp.SendAsync(ArcadeTop, easyTop)).ShouldBeOk<ArcadeTopDto>();
        var runnerUpGameId = await StartArcadeGame(runnerUp, "easy");
        var winnerGameId = await StartArcadeGame(winner, "easy");

        // ACT
        (await runnerUp.SendAsync(Guess(runnerUpGameId), body: new { word = FirstGuess }))
            .ShouldHaveStatus(HttpStatusCode.OK);
        (await runnerUp.SendAsync(Guess(runnerUpGameId), body: new { word = SecretWord }))
            .ShouldHaveStatus(HttpStatusCode.OK);
        (await winner.SendAsync(Guess(winnerGameId), body: new { word = SecretWord }))
            .ShouldHaveStatus(HttpStatusCode.OK);
        var ranking = await ReadEventually<ArcadeTopDto>(
            () => runnerUp.SendAsync(ArcadeTop, easyTop),
            response => response.Top.Length == 2);

        // ASSERT
        empty.Top.ShouldBeEmpty();
        ranking.Top.ShouldBe([
            new ArcadeTopEntryDto(1, "ArcadeWinner", 1, 1m),
            new ArcadeTopEntryDto(2, "ArcadeRunnerUp", 1, 2m)
        ]);
        ranking.PlayerTopInfo.Place.ShouldBe(2);
        var mediumTop = (await runnerUp.SendAsync(ArcadeTop, "?difficultyCode=medium&topN=10")).ShouldBeOk<ArcadeTopDto>();
        mediumTop.Top.ShouldBeEmpty();
    }

    private async Task RecordNineDailyWins(DateOnly day)
    {
        await RecordDailyWins(count: 4, incorrectGuesses: [], duration: TimeSpan.Zero);
        await RecordDailyWins(count: 5, incorrectGuesses: [FirstGuess, "груша"], duration: TimeSpan.FromSeconds(9));

        async Task RecordDailyWins(int count, string[] incorrectGuesses, TimeSpan duration)
        {
            for (var i = 0; i < count; i++)
            {
                using var player = CreateGuestClient();
                var gameId = await StartDailyGameForDay(player, day);
                foreach (var guess in incorrectGuesses)
                {
                    await GuessWord(player, gameId, guess, "NotGuessed");
                }

                Clock.Advance(duration);
                await GuessWord(player, gameId, SecretWord, "Guessed");
                await ReadPlayerStats(player, day);
            }
        }
    }

    private async Task RecordTwoOnTimeDailyWins(GameApiClient player)
    {
        var tomorrow = Today.AddDays(1);
        const string tomorrowWord = "слива";
        using var admin = await CreateAdminClient();
        await ScheduleDailyWord(admin, Today, SecretWord);
        await ScheduleDailyWord(admin, tomorrow, tomorrowWord);

        await WinDailyGameForDay(player, Today, SecretWord);
        await ReadEventually<PlayerStreakDto>(() => player.SendAsync(PlayerStreak), response => response.Streak == 1);
        Clock.Advance(TimeSpan.FromDays(1));
        await WinDailyGameForDay(player, tomorrow, tomorrowWord);
        await ReadEventually<PlayerStreakDto>(() => player.SendAsync(PlayerStreak), response => response.Streak == 2);
    }

    private async Task SurrenderDailyGameAndWaitForProjection(DateOnly day)
    {
        using var player = CreateGuestClient();
        var gameId = await StartDailyGameForDay(player, day);

        await Services.TrackActivity(TimeSpan.FromSeconds(20))
            .WaitForExecutionOf<GameFinishedEvent>(1)
            .ExecuteAndWaitAsync(SurrenderGame);

        async Task SurrenderGame(IMessageContext _)
        {
            (await player.SendAsync(Surrender(gameId))).ShouldHaveStatus(HttpStatusCode.OK);
        }
    }

    private async Task WinDailyGameForDay(GameApiClient player, DateOnly day, string word)
    {
        var gameId = await StartDailyGameForDay(player, day);
        await GuessWord(player, gameId, FirstGuess, "NotGuessed");
        Clock.Advance(TimeSpan.FromSeconds(3));
        await GuessWord(player, gameId, word, "Guessed");
    }

    private static async Task<Guid> StartDailyGameForDay(GameApiClient player, DateOnly day) =>
        (await player.SendAsync(StartForDay(day))).ShouldBeOk<GameIdDto>().Id;

    private static async Task GuessWord(GameApiClient player, Guid gameId, string word, string expectedStatus)
    {
        var outcome = (await player.SendAsync(Guess(gameId), body: new { word })).ShouldBeOk<GuessOutcomeDto>();
        outcome.GuessStatus.ShouldBe(expectedStatus);
    }

    private static Task<DailyPlayerStatsDto> ReadPlayerStats(GameApiClient player, DateOnly day) =>
        ReadEventually<DailyPlayerStatsDto>(() => player.SendAsync(DailyPlayerStats(day)), _ => true, HttpStatusCode.NotFound);

    private static async Task<T> ReadEventually<T>(
        Func<Task<GameApiResponse>> query,
        Func<T, bool> isReady,
        HttpStatusCode? pendingStatus = null)
    {
        var ct = TestContext.Current.CancellationToken;
        var timeout = TimeSpan.FromSeconds(20);
        var elapsed = Stopwatch.StartNew();
        GameApiResponse? lastResponse = null;
        try
        {
            var remaining = timeout;
            while (remaining > TimeSpan.Zero)
            {
                lastResponse = await query().WaitAsync(remaining, ct);
                if (lastResponse.Status != pendingStatus)
                {
                    var response = lastResponse.ShouldBeOk<T>();
                    if (isReady(response))
                    {
                        return response;
                    }
                }

                await Task.Delay(TimeSpan.FromMilliseconds(50), ct);
                remaining = timeout - elapsed.Elapsed;
            }
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException(GetTimeoutMessage(lastResponse), ex);
        }

        throw new TimeoutException(GetTimeoutMessage(lastResponse));
    }

    private static string GetTimeoutMessage(GameApiResponse? lastResponse) =>
        lastResponse is null
            ? "Timed out before receiving a statistics response."
            : $"Timed out waiting for {lastResponse.Request}. Last response was {(int)lastResponse.Status}: {lastResponse.Body}";

    private sealed record DailyStatsResponse(DailyStatsDto? Stats);

    private sealed record DailyStatsDto(int MedianScore, int MedianAttempts, string MedianDuration);

    private sealed record DailyPlayerStatsDto(
        int Score, int AttemptsCount, string Duration, int ScoreBetterThanPercent,
        int AttemptsCountBetterThanPercent, int DurationBetterThanPercent);

    private sealed record PlayerStreakDto(int Streak);

    private sealed record StreakTopDto(StreakTopEntryDto[] Top, PlayerPlaceDto CurrentPlayerTopInfo);

    private sealed record StreakTopEntryDto(string PlayerName, int Streak);

    private sealed record PlayerPlaceDto(int? Place);

    private sealed record ArcadeTopDto(ArcadeTopEntryDto[] Top, PlayerPlaceDto PlayerTopInfo);

    private sealed record ArcadeTopEntryDto(int Place, string PlayerName, int GuessedGames, decimal AverageScore);
}
