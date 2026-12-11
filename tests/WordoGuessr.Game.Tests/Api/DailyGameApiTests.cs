using System.Net;
using System.Text.Json;
using Shouldly;
using WordoGuessr.Testing.Common.PostgreSql;
using Xunit;
using static WordoGuessr.Game.Tests.Api.GameApiRoutes;

namespace WordoGuessr.Game.Tests.Api;

public sealed class DailyGameApiTests : GameApiTest
{
    public DailyGameApiTests(PostgreSqlAssemblyFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task StartDailyGame_ShouldAllowTodayAndPastDaysOnly()
    {
        // ARRANGE
        var yesterday = Today.AddDays(-1);
        var tomorrow = Today.AddDays(1);
        using var admin = await CreateAdminClient();
        using var player = CreateGuestClient();

        (await player.SendAsync(TodayGame)).ShouldBeProblem(HttpStatusCode.NotFound, "ScheduleNotFound");
        (await player.SendAsync(StartToday)).ShouldBeProblem(HttpStatusCode.NotFound, "ScheduleNotFound");

        await ScheduleDailyWord(admin, Today, "яблоко");
        await ScheduleDailyWord(admin, yesterday, "груша");
        await ScheduleDailyWord(admin, tomorrow, "слива");

        // ACT
        var noGameToday = (await player.SendAsync(TodayGame)).ShouldBeOk<GameResponse<DailyGameInfoDto>>();
        var noGameYesterday = (await player.SendAsync(GameForDay(yesterday))).ShouldBeOk<GameResponse<GameIdDto>>();
        var today = (await player.SendAsync(StartToday)).ShouldBeOk<GameIdDto>();
        var past = (await player.SendAsync(StartForDay(yesterday))).ShouldBeOk<GameIdDto>();

        // ASSERT
        noGameToday.Game.ShouldBeNull();
        noGameYesterday.Game.ShouldBeNull();
        today.Id.ShouldNotBe(past.Id);
        var todayInfo = (await player.SendAsync(TodayGame)).ShouldBeOkGame<DailyGameInfoDto>();
        todayInfo.IsToday.ShouldBeTrue();
        todayInfo.State.ShouldBe("Active");
        var savedPastGame = (await player.SendAsync(GameForDay(yesterday))).ShouldBeOkGame<GameIdDto>();
        var savedTodayGame = (await player.SendAsync(GameForDay(Today))).ShouldBeOkGame<GameIdDto>();
        savedPastGame.Id.ShouldBe(past.Id);
        savedTodayGame.Id.ShouldBe(today.Id);
        (await player.SendAsync(GameForDay(tomorrow)))
            .ShouldBeProblem(HttpStatusCode.NotFound, "ScheduleNotFound");
        (await player.SendAsync(StartForDay(tomorrow)))
            .ShouldBeProblem(HttpStatusCode.NotFound, "ScheduleNotFound");

        var firstPage = (await player.SendAsync(DailyHistory, "?skip=0&take=1")).ShouldBeOk<GamesPageDto<DailyGameInfoDto>>();
        firstPage.HasMore.ShouldBeTrue();
        firstPage.Games.ShouldHaveSingleItem().Day.ShouldBe(Today);
        var secondPage = (await player.SendAsync(DailyHistory, "?skip=1&take=1")).ShouldBeOk<GamesPageDto<DailyGameInfoDto>>();
        secondPage.HasMore.ShouldBeFalse();
        secondPage.Games.ShouldHaveSingleItem().Day.ShouldBe(yesterday);
    }

    [Fact]
    public async Task GetDailyHistory_AsAnotherGuest_ShouldHideTheOwnersProgress()
    {
        // ARRANGE
        using var admin = await CreateAdminClient();
        await ScheduleDailyWord(admin, Today, SecretWord);
        using var owner = CreateGuestClient();
        using var other = CreateGuestClient();
        var gameId = (await owner.SendAsync(StartToday)).ShouldBeOk<GameIdDto>().Id;
        (await owner.SendAsync(Guess(gameId), body: new { word = SecretWord })).ShouldHaveStatus(HttpStatusCode.OK);

        // ACT
        var ownerHistory = (await owner.SendAsync(DailyHistory, "?skip=0&take=1")).ShouldBeOk<GamesPageDto<DailyGameInfoDto>>();
        var otherHistory = (await other.SendAsync(DailyHistory, "?skip=0&take=1")).ShouldBeOk<GamesPageDto<DailyGameInfoDto>>();

        // ASSERT
        var ownerEntry = ownerHistory.Games.ShouldHaveSingleItem();
        ownerEntry.State.ShouldBe("Guessed");
        ownerEntry.GuessedAtGameDay.ShouldBe(true);
        ownerEntry.GameWord.ShouldNotBeNull().Word.ShouldBe(SecretWord);

        var otherEntry = otherHistory.Games.ShouldHaveSingleItem();
        otherEntry.Day.ShouldBe(ownerEntry.Day);
        otherEntry.State.ShouldBeNull();
        otherEntry.GuessedAtGameDay.ShouldBeNull();
        otherEntry.GameWord.ShouldBeNull();
    }

    [Fact]
    public async Task StartToday_WithConcurrentRequestsForSameGuest_ShouldCreateOneGame()
    {
        // ARRANGE
        using var admin = await CreateAdminClient();
        await ScheduleDailyWord(admin, Today, SecretWord);
        using var player = CreateGuestClient();
        // Establish the guest session before sending the concurrent start requests.
        var beforeStart = (await player.SendAsync(TodayGame)).ShouldBeOk<GameResponse<DailyGameInfoDto>>();
        beforeStart.Game.ShouldBeNull();

        // ACT
        var responses = await RunWithConcurrentSaves(
            () => player.SendAsync(StartToday),
            () => player.SendAsync(StartToday));

        // ASSERT
        var statuses = responses.Select(response => response.Status);
        statuses.ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict], ignoreOrder: true);

        var success = responses.Single(response => response.Status == HttpStatusCode.OK);
        var conflict = responses.Single(response => response.Status == HttpStatusCode.Conflict);
        var started = success.ShouldBeOk<GameIdDto>();
        conflict.ShouldBeProblem(HttpStatusCode.Conflict, "AlreadyHasActiveGame");

        var savedGame = (await player.SendAsync(GameForDay(Today))).ShouldBeOkGame<GameIdDto>();
        savedGame.Id.ShouldBe(started.Id);
    }

    [Fact]
    public async Task SurrenderToday_ShouldRevealWordAfterLocalMidnight()
    {
        // ARRANGE
        var beforeLocalMidnight = new DateTimeOffset(Today.ToDateTime(new TimeOnly(23, 59)), TimeSpan.FromHours(5));
        Clock.SetUtcNow(beforeLocalMidnight.ToUniversalTime());
        using var admin = await CreateAdminClient();
        await ScheduleDailyWord(admin, Today, SecretWord);
        await ScheduleDailyWord(admin, Today.AddDays(1), "груша");
        using var player = CreateGuestClient();
        var startedGame = (await player.SendAsync(StartToday)).ShouldBeOk<GameIdDto>();
        var gameForDay = GameForDay(Today);

        // ACT
        (await player.SendAsync(Surrender(startedGame.Id))).ShouldHaveStatus(HttpStatusCode.OK);
        var todayBeforeMidnight = (await player.SendAsync(TodayGame)).ShouldBeOkGame<DailyGameInfoDto>();
        var beforeMidnight = (await player.SendAsync(gameForDay)).ShouldBeOkGame<GameDto>();
        Clock.Advance(TimeSpan.FromMinutes(2));
        var afterMidnight = (await player.SendAsync(gameForDay)).ShouldBeOkGame<GameDto>();

        // ASSERT
        todayBeforeMidnight.State.ShouldBe("Surrendered");
        ShouldHideSurrenderedWord(todayBeforeMidnight.GameWord.ShouldNotBeNull());
        ShouldHideSurrenderedWord(beforeMidnight.GameWord);

        var revealedWord = afterMidnight.GameWord;
        revealedWord.Status.ShouldBe("displayAndSecret");
        revealedWord.SecretWord.GetString().ShouldBe(SecretWord);
        var nextDay = (await player.SendAsync(TodayGame)).ShouldBeOk<GameResponse<DailyGameInfoDto>>();
        nextDay.Game.ShouldBeNull();
        var nextGame = (await player.SendAsync(StartToday)).ShouldBeOk<GameIdDto>();
        nextGame.Id.ShouldNotBe(startedGame.Id);
    }

    [Fact]
    public async Task Share_WhenGameIsActive_ShouldReturnConflict()
    {
        // ARRANGE
        using var owner = await CreatePlayerClient();
        var gameId = await StartScheduledDailyGame(owner);

        // ACT
        var response = await owner.SendAsync(Share(gameId));

        // ASSERT
        response.ShouldBeProblem(HttpStatusCode.Conflict, "GameIsActive");
    }

    [Fact]
    public async Task Share_AsAnotherPlayer_ShouldNotPublishFinishedGame()
    {
        // ARRANGE
        using var owner = await CreatePlayerClient();
        using var viewer = CreateGuestClient();
        var gameId = await WinScheduledDailyGame(owner);

        // ACT
        var response = await viewer.SendAsync(Share(gameId));
        var ownerShare = (await owner.SendAsync(GetShare(gameId))).ShouldBeOk<ShareResponse>();

        // ASSERT
        response.ShouldBeProblem(HttpStatusCode.NotFound, "GameNotFound");
        ownerShare.Share.ShouldBeNull();
    }

    [Fact]
    public async Task Share_AsOwner_ShouldKeepSamePublicIdWhenPublishedAgain()
    {
        // ARRANGE
        using var owner = await CreatePlayerClient();
        using var viewer = CreateGuestClient();
        var gameId = await WinScheduledDailyGame(owner);

        // ACT
        var published = (await owner.SendAsync(Share(gameId))).ShouldBeOk<ShareDto>();
        var republished = (await owner.SendAsync(Share(gameId))).ShouldBeOk<ShareDto>();
        var ownerShare = (await owner.SendAsync(GetShare(gameId))).ShouldBeOk<ShareResponse>();
        var viewerShare = (await viewer.SendAsync(GetShare(gameId))).ShouldBeOk<ShareResponse>();

        // ASSERT
        republished.PublicId.ShouldBe(published.PublicId);
        ownerShare.Share.ShouldNotBeNull().PublicId.ShouldBe(published.PublicId);
        viewerShare.Share.ShouldBeNull();
    }

    [Fact]
    public async Task Unshare_AsAnotherPlayer_ShouldKeepGamePublic()
    {
        // ARRANGE
        using var owner = await CreatePlayerClient();
        using var viewer = CreateGuestClient();
        var gameId = await WinScheduledDailyGame(owner);
        var published = (await owner.SendAsync(Share(gameId))).ShouldBeOk<ShareDto>();

        // ACT
        var revoke = await viewer.SendAsync(Unshare(gameId));
        var sharedGame = await viewer.SendAsync(SharedGame(published.PublicId));

        // ASSERT
        revoke.ShouldHaveStatus(HttpStatusCode.NoContent);
        sharedGame.ShouldHaveStatus(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Unshare_AsOwner_ShouldRevokePublicAccess()
    {
        // ARRANGE
        using var owner = await CreatePlayerClient();
        using var viewer = CreateGuestClient();
        var gameId = await WinScheduledDailyGame(owner);
        var published = (await owner.SendAsync(Share(gameId))).ShouldBeOk<ShareDto>();

        // ACT
        var revoke = await owner.SendAsync(Unshare(gameId));
        var sharedGame = await viewer.SendAsync(SharedGame(published.PublicId));

        // ASSERT
        revoke.ShouldHaveStatus(HttpStatusCode.NoContent);
        revoke.Body.ShouldBeEmpty();
        sharedGame.ShouldBeProblem(HttpStatusCode.NotFound, "GameNotFound");
    }

    [Fact]
    public async Task GetSharedGame_WhenViewerWins_ShouldRevealSpoilers()
    {
        // ARRANGE
        using var admin = await CreateAdminClient();
        await ScheduleDailyWord(admin, Today, SecretWord);
        using var owner = await CreatePlayerClient("ShareOwner");
        using var viewer = CreateGuestClient();
        var ownerGameId = (await owner.SendAsync(StartToday)).ShouldBeOk<GameIdDto>().Id;
        (await owner.SendAsync(Guess(ownerGameId), body: new { word = FirstGuess })).ShouldHaveStatus(HttpStatusCode.OK);
        (await owner.SendAsync(Guess(ownerGameId), body: new { word = SecretWord })).ShouldHaveStatus(HttpStatusCode.OK);
        var publicId = (await owner.SendAsync(Share(ownerGameId))).ShouldBeOk<ShareDto>().PublicId;

        // ACT
        var hidden = await ReadSharedGame<HiddenSpoilersDto>(viewer, publicId);
        var viewerGameId = (await viewer.SendAsync(StartToday)).ShouldBeOk<GameIdDto>().Id;
        (await viewer.SendAsync(Guess(viewerGameId), body: new { word = SecretWord })).ShouldHaveStatus(HttpStatusCode.OK);
        var visible = await ReadSharedGame<VisibleSpoilersDto>(viewer, publicId);

        // ASSERT
        ShouldHideSharedSpoilers(hidden, "ViewerGameNotFinished", guessCount: 2);
        visible.PlayerName.ShouldBe("ShareOwner");
        ShouldShowSharedSpoilers(visible, secretWord: SecretWord, words: [FirstGuess, SecretWord]);
    }

    [Fact]
    public async Task GetSharedGame_AfterViewerSurrendersToday_ShouldHideSpoilersUntilLocalMidnight()
    {
        // ARRANGE
        var beforeLocalMidnight = new DateTimeOffset(Today.ToDateTime(new TimeOnly(23, 59)), TimeSpan.FromHours(5));
        Clock.SetUtcNow(beforeLocalMidnight.ToUniversalTime());
        using var admin = await CreateAdminClient();
        await ScheduleDailyWord(admin, Today, SecretWord);
        using var owner = await CreatePlayerClient();
        using var viewer = CreateGuestClient();
        var ownerGameId = (await owner.SendAsync(StartToday)).ShouldBeOk<GameIdDto>().Id;
        (await owner.SendAsync(Guess(ownerGameId), body: new { word = SecretWord }))
            .ShouldHaveStatus(HttpStatusCode.OK);
        var publicId = (await owner.SendAsync(Share(ownerGameId))).ShouldBeOk<ShareDto>().PublicId;
        var viewerGameId = (await viewer.SendAsync(StartToday)).ShouldBeOk<GameIdDto>().Id;

        // ACT
        (await viewer.SendAsync(Surrender(viewerGameId))).ShouldHaveStatus(HttpStatusCode.OK);
        var beforeMidnight = await ReadSharedGame<HiddenSpoilersDto>(viewer, publicId);
        Clock.Advance(TimeSpan.FromMinutes(2));
        var afterMidnight = await ReadSharedGame<VisibleSpoilersDto>(viewer, publicId);

        // ASSERT
        ShouldHideSharedSpoilers(beforeMidnight, "ViewerSurrenderedHiddenForToday", guessCount: 1);
        ShouldShowSharedSpoilers(afterMidnight, secretWord: SecretWord, words: [SecretWord]);
    }

    private async Task<Guid> StartScheduledDailyGame(GameApiClient player)
    {
        using var admin = await CreateAdminClient();
        await ScheduleDailyWord(admin, Today, SecretWord);
        return (await player.SendAsync(StartToday)).ShouldBeOk<GameIdDto>().Id;
    }

    private async Task<Guid> WinScheduledDailyGame(GameApiClient player)
    {
        var gameId = await StartScheduledDailyGame(player);
        (await player.SendAsync(Guess(gameId), body: new { word = SecretWord })).ShouldHaveStatus(HttpStatusCode.OK);
        return gameId;
    }

    private static async Task<SharedGameDto<TSpoilers>> ReadSharedGame<TSpoilers>(GameApiClient viewer, Guid publicId)
        where TSpoilers : class
    {
        var response = await viewer.SendAsync(SharedGame(publicId));
        return response.ShouldBeOkGame<SharedGameDto<TSpoilers>>();
    }

    private static void ShouldHideSurrenderedWord(GameWordDto gameWord)
    {
        gameWord.Status.ShouldBe("display");
        gameWord.SecretWordUnavailableReason.ShouldBe("SurrenderedHiddenForToday");
        gameWord.SecretWord.ValueKind.ShouldBe(JsonValueKind.Undefined);
    }

    private static void ShouldHideSharedSpoilers(SharedGameDto<HiddenSpoilersDto> game, string reason, int guessCount)
    {
        var spoilers = game.Spoilers;
        spoilers.Visibility.ShouldBe("hidden");
        spoilers.Reason.ShouldBe(reason);
        spoilers.GameWord.ValueKind.ShouldBe(JsonValueKind.Undefined);
        spoilers.Guesses.Length.ShouldBe(guessCount);
        spoilers.Guesses.ShouldAllBe(guess => guess.Word.ValueKind == JsonValueKind.Undefined);
        game.AllGuesses.Length.ShouldBe(guessCount);
        game.AllGuesses.Where(guess => guess.Word is not null).ShouldBeEmpty();
    }

    private static void ShouldShowSharedSpoilers(SharedGameDto<VisibleSpoilersDto> game, string secretWord, string[] words)
    {
        var spoilers = game.Spoilers;
        spoilers.Visibility.ShouldBe("visible");
        spoilers.GameWord.Word.ShouldBe(secretWord);
        spoilers.Guesses.Select(guess => guess.Word).ShouldBe(words);
    }

    private sealed record DailyGameInfoDto(
        DateOnly Day, string? State, bool? GuessedAtGameDay, bool IsToday, GameWordDto? GameWord);

    private sealed record ShareResponse(ShareDto? Share);

    private sealed record ShareDto(Guid PublicId);

    private sealed record SharedGameDto<TSpoilers>(string PlayerName, SharedGuessDto[] AllGuesses, TSpoilers Spoilers)
        where TSpoilers : class;

    private sealed record SharedGuessDto(string? Word);

    private sealed record HiddenSpoilersDto(
        string Visibility, string Reason, HiddenGuessDto[] Guesses, JsonElement GameWord = default);

    private sealed record HiddenGuessDto(JsonElement Word = default);

    private sealed record VisibleSpoilersDto(string Visibility, GameWordDto GameWord, SharedGuessDto[] Guesses);
}
