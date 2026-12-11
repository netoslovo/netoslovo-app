using System.Net;
using System.Text;
using Shouldly;
using WordoGuessr.Testing.Common.PostgreSql;
using Xunit;
using static WordoGuessr.Game.Tests.Api.GameApiRoutes;

namespace WordoGuessr.Game.Tests.Api;

public sealed class ArcadeGameApiTests : GameApiTest
{
    public ArcadeGameApiTests(PostgreSqlAssemblyFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task CreateArcade_ShouldPersistNewGamesAndListNewestFirst()
    {
        // ARRANGE
        await AddSource(SecretWord);
        await AddSource("груша", difficultyCode: "medium");
        using var owner = CreateGuestClient();

        var initialLatest = (await owner.SendAsync(LatestArcade)).ShouldBeOk<GameResponse<GameIdDto>>();
        initialLatest.Game.ShouldBeNull();

        // ACT
        var first = (await owner.SendAsync(CreateArcade, body: new { difficultyCode = "easy" })).ShouldBeOk<GameDto>();
        Clock.Advance(TimeSpan.FromSeconds(1));
        var secondId = await StartArcadeGame(owner, "medium");

        // ASSERT
        first.Difficulty.Code.ShouldBe("easy");
        first.GameState.ShouldBe("Active");
        first.AllGuesses.ShouldBeEmpty();
        first.CurrentGuess.ShouldBeNull();
        first.GameWord.Status.ShouldBe("display");

        var byId = await owner.SendAsync(ArcadeById(first.Id));
        var loadedGame = byId.ShouldBeOkGame<GameIdDto>();
        byId.Actor.ShouldBe("guest");
        loadedGame.Id.ShouldBe(first.Id);
        var latest = (await owner.SendAsync(LatestArcade)).ShouldBeOkGame<GameIdDto>();
        latest.Id.ShouldBe(secondId);

        var firstPage = (await owner.SendAsync(ArcadeHistory, "?skip=0&take=1")).ShouldBeOk<GamesPageDto<GameIdDto>>();
        firstPage.HasMore.ShouldBeTrue();
        firstPage.Games.ShouldHaveSingleItem().Id.ShouldBe(secondId);
        var secondPage = (await owner.SendAsync(ArcadeHistory, "?skip=1&take=1")).ShouldBeOk<GamesPageDto<GameIdDto>>();
        secondPage.HasMore.ShouldBeFalse();
        secondPage.Games.ShouldHaveSingleItem().Id.ShouldBe(first.Id);
    }

    [Fact]
    public async Task GetArcadeGameAndGuess_AsAnotherGuest_ShouldHideGameAndRejectGuesses()
    {
        // ARRANGE
        await AddSource(SecretWord);
        using var owner = CreateGuestClient();
        using var other = CreateGuestClient();
        var gameId = await StartArcadeGame(owner, "easy");

        // ACT
        var requestedGame = (await other.SendAsync(ArcadeById(gameId))).ShouldBeOk<GameResponse<GameIdDto>>();
        var history = (await other.SendAsync(ArcadeHistory, "?skip=0&take=1")).ShouldBeOk<GamesPageDto<GameIdDto>>();
        var guess = await other.SendAsync(Guess(gameId), body: new { word = SecretWord });

        // ASSERT
        requestedGame.Game.ShouldBeNull();
        history.Games.ShouldBeEmpty();
        guess.ShouldBeProblem(HttpStatusCode.NotFound, "GameNotFound");
    }

    [Fact]
    public async Task CreateArcade_WhenGuestHasUsedAllSources_ShouldRejectOnlyThatGuest()
    {
        // ARRANGE
        await AddSource(SecretWord);
        using var owner = CreateGuestClient();
        using var other = CreateGuestClient();
        var gameId = await StartArcadeGame(owner, "easy");

        // ACT
        var ownerRetry = await owner.SendAsync(CreateArcade, body: new { difficultyCode = "easy" });
        var otherGameId = await StartArcadeGame(other, "easy");

        // ASSERT
        ownerRetry.ShouldBeProblem(HttpStatusCode.NotFound, "NoMorePossibleGames");
        otherGameId.ShouldNotBe(gameId);
    }

    [Fact]
    public async Task Guess_ShouldPersistOnlyNewAttemptsAndRevealWordAfterWin()
    {
        // ARRANGE
        await AddSource(SecretWord);
        using var player = await CreatePlayerClient();
        var created = await player.SendAsync(CreateArcade, body: new { difficultyCode = "easy" });
        var id = created.ShouldBeOk<GameIdDto>().Id;

        // ACT
        var first = (await player.SendAsync(Guess(id), body: new { word = FirstGuess })).ShouldBeOk<GuessOutcomeDto>();
        var repeated = (await player.SendAsync(Guess(id), body: new { word = FirstGuess })).ShouldBeOk<GuessOutcomeDto>();
        var afterRepeat = await ReadArcadeGame(player, id);
        var win = (await player.SendAsync(Guess(id), body: new { word = SecretWord })).ShouldBeOk<GuessOutcomeDto>();

        // ASSERT
        created.Actor.ShouldNotBeNull().ShouldStartWith("authenticated:");
        first.GuessStatus.ShouldBe("NotGuessed");
        first.Score.ShouldBe(1);
        repeated.GuessStatus.ShouldBe("AlreadyTried");
        afterRepeat.AllGuesses.Length.ShouldBe(1);
        afterRepeat.Score.ShouldBe(1);
        win.GuessStatus.ShouldBe("Guessed");
        win.AllGuesses.Length.ShouldBe(2);

        var game = await ReadArcadeGame(player, id);
        game.GameState.ShouldBe("Guessed");
        game.GameWord.Status.ShouldBe("secret");
        game.GameWord.Word.ShouldBe(SecretWord);
        (await player.SendAsync(Guess(id), body: new { word = FirstGuess }))
            .ShouldBeProblem(HttpStatusCode.NotFound, "GameNotFound");
    }

    [Fact]
    public async Task Guess_WithConcurrentUpdates_ShouldPersistOnlyTheAcceptedGuess()
    {
        // ARRANGE
        await AddSource("яблоко");
        using var player = CreateGuestClient();
        var gameId = await StartArcadeGame(player, "easy");
        Clock.Advance(TimeSpan.FromSeconds(1));

        // ACT
        var responses = await RunWithConcurrentSaves(
            () => player.SendAsync(Guess(gameId), body: new { word = "банан" }),
            () => player.SendAsync(Guess(gameId), body: new { word = "груша" }));

        // ASSERT
        var statuses = responses.Select(response => response.Status);
        statuses.ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict], ignoreOrder: true);

        var success = responses.Single(response => response.Status == HttpStatusCode.OK);
        var conflict = responses.Single(response => response.Status == HttpStatusCode.Conflict);
        var accepted = success.ShouldBeOk<GuessOutcomeDto>();
        conflict.ShouldBeProblem(HttpStatusCode.Conflict, "GameStateChanged");

        var savedGame = await ReadArcadeGame(player, gameId);
        var persistedGuess = savedGame.AllGuesses.ShouldHaveSingleItem().Guess;
        var acceptedWord = accepted.CurrentGuess.Word;
        persistedGuess.Word.ShouldBe(acceptedWord);
        savedGame.Score.ShouldBe(1);
    }

    [Fact]
    public async Task RevealHints_ShouldPersistRevealedPositionsAndChargeForUsedHints()
    {
        // ARRANGE
        await AddSource(SecretWord);
        using var player = CreateGuestClient();
        var id = await StartArcadeGame(player, "easy");

        // ACT
        var letterBeforeLength = await player.SendAsync(RandomLetter(id));
        var lengthHint = (await player.SendAsync(WordLength(id))).ShouldBeOk<DisplayHintDto>();
        var letterHint = (await player.SendAsync(RandomLetter(id))).ShouldBeOk<DisplayHintDto>();
        var halfwayHint = (await player.SendAsync(HalfwayWord(id))).ShouldBeOk<GuessHintDto>();

        // ASSERT
        letterBeforeLength.ShouldBeProblem(HttpStatusCode.Conflict, "LengthShouldBeRevealedFirst");
        var lengthCells = lengthHint.DisplayWord.Cells.ShouldNotBeNull();
        lengthCells.Length.ShouldBe(SecretWord.Length);
        lengthHint.Score.ShouldBe(20);

        var letterCells = letterHint.DisplayWord.Cells.ShouldNotBeNull();
        var revealedPositions = Enumerable.Range(0, letterCells.Length).Where(position => letterCells[position].Revealed);
        var revealedIndex = revealedPositions.ShouldHaveSingleItem();
        var revealedLetter = SecretWord[revealedIndex];
        letterCells[revealedIndex].Value.ShouldBe(revealedLetter);
        letterHint.Score.ShouldBe(36);
        letterHint.HintsInfo.RevealLetterHintsLeft.ShouldBe(1);
        halfwayHint.GuessOutcome.CurrentGuess.Source.ShouldBe("Hint");
        halfwayHint.HintsInfo.NeighbourHintsLeft.ShouldBe(2);

        var game = await ReadArcadeGame(player, id);
        var savedDisplay = game.GameWord.DisplayWord.ShouldNotBeNull();
        var savedCells = savedDisplay.Cells.ShouldNotBeNull();
        var savedLetter = savedCells[revealedIndex];
        savedLetter.Revealed.ShouldBeTrue();
        savedLetter.Value.ShouldBe(revealedLetter);
        game.AllGuesses.Length.ShouldBe(1);
        (await player.SendAsync(WordLength(id)))
            .ShouldBeProblem(HttpStatusCode.Conflict, "LengthAlreadyRevealed");

        var lastLetter = (await player.SendAsync(RandomLetter(id))).ShouldBeOk<DisplayHintDto>();
        lastLetter.HintsInfo.RevealLetterHintsLeft.ShouldBe(0);
        (await player.SendAsync(RandomLetter(id)))
            .ShouldBeProblem(HttpStatusCode.Conflict, "RevealLetterLimit");
    }

    [Fact]
    public async Task CreateArcadeAndListHistory_WithInvalidRequests_ShouldKeepExistingGameUnchanged()
    {
        // ARRANGE
        await AddSource(SecretWord);
        using var player = CreateGuestClient();
        var gameId = await StartArcadeGame(player, "easy");

        // ACT
        var unknownDifficulty = await player.SendAsync(CreateArcade, body: new { difficultyCode = "unknown" });
        var malformedBody = await player.SendAsync(
            HttpMethod.Post, CreateArcade.Path, new StringContent("{", Encoding.UTF8, "application/json"));
        var invalidPage = await player.SendAsync(ArcadeHistory, "?skip=-1&take=51");
        var game = await ReadArcadeGame(player, gameId);
        var history = (await player.SendAsync(ArcadeHistory, "?skip=0&take=10")).ShouldBeOk<GamesPageDto<GameIdDto>>();

        // ASSERT
        var difficultyProblem = unknownDifficulty.ShouldBeProblem(HttpStatusCode.BadRequest);
        var difficultyErrors = difficultyProblem.Errors.ShouldNotBeNull();
        difficultyErrors["DifficultyCode"].ShouldHaveSingleItem();

        var bodyProblem = malformedBody.ShouldBeProblem(HttpStatusCode.BadRequest);
        var bodyErrors = bodyProblem.Errors.ShouldNotBeNull();
        bodyErrors["request"].ShouldHaveSingleItem();

        var paginationErrors = invalidPage.ShouldBeProblem(HttpStatusCode.BadRequest).Errors.ShouldNotBeNull();
        paginationErrors["Skip"].ShouldHaveSingleItem();
        paginationErrors["Take"].ShouldHaveSingleItem();

        game.GameState.ShouldBe("Active");
        game.Score.ShouldBe(0);
        game.AllGuesses.ShouldBeEmpty();
        history.Games.ShouldHaveSingleItem().Id.ShouldBe(gameId);
    }

    [Theory]
    [InlineData("локомотив", HttpStatusCode.NotFound, "WordNotFound")]
    [InlineData("12!", HttpStatusCode.UnprocessableEntity, "InvalidInput")]
    public async Task Guess_WithInvalidWord_ShouldKeepExistingGameUnchanged(
        string word, HttpStatusCode expectedStatus, string expectedCode)
    {
        // ARRANGE
        await AddSource(SecretWord);
        using var player = CreateGuestClient();
        var gameId = await StartArcadeGame(player, "easy");

        // ACT
        var response = await player.SendAsync(Guess(gameId), body: new { word });
        var game = await ReadArcadeGame(player, gameId);
        var history = (await player.SendAsync(ArcadeHistory, "?skip=0&take=10")).ShouldBeOk<GamesPageDto<GameIdDto>>();

        // ASSERT
        response.ShouldBeProblem(expectedStatus, expectedCode);
        game.GameState.ShouldBe("Active");
        game.Score.ShouldBe(0);
        game.AllGuesses.ShouldBeEmpty();
        history.Games.ShouldHaveSingleItem().Id.ShouldBe(gameId);
    }

    [Fact]
    public async Task Guess_AfterWordsVersionChanges_ShouldRecalculateExistingGuessesAndAllowRetry()
    {
        // ARRANGE
        await AddSource(SecretWord, versions: [1, 2]);
        using var player = CreateGuestClient();
        var id = await StartArcadeGame(player, "easy");
        var first = (await player.SendAsync(Guess(id), body: new { word = FirstGuess })).ShouldBeOk<GuessOutcomeDto>();
        first.CurrentGuess.Distance.ShouldBe(7);
        Words.Version = 2;

        // ACT
        var outdated = await player.SendAsync(Guess(id), body: new { word = SecretWord });
        var game = await ReadArcadeGame(player, id);
        var retried = await player.SendAsync(Guess(id), body: new { word = SecretWord });

        // ASSERT
        outdated.ShouldBeProblem(HttpStatusCode.Conflict, "WordsVersionChanged");
        var recalculated = game.AllGuesses.ShouldHaveSingleItem().Guess;
        recalculated.Word.ShouldBe(FirstGuess);
        recalculated.Distance.ShouldBe(9);
        retried.ShouldBeOk<GuessOutcomeDto>().GuessStatus.ShouldBe("Guessed");
    }

    [Fact]
    public async Task Guess_WhenSourceIsRemoved_ShouldCancelGame()
    {
        // ARRANGE
        await AddSource(SecretWord);
        using var player = CreateGuestClient();
        var id = await StartArcadeGame(player, "easy");
        Words.RemovedWord = SecretWord;

        // ACT
        var response = await player.SendAsync(Guess(id), body: new { word = FirstGuess });
        var game = await ReadArcadeGame(player, id);

        // ASSERT
        response.ShouldBeProblem(HttpStatusCode.Conflict, "GameSourceNotFound");
        game.GameState.ShouldBe("Cancelled");
        game.GameWord.Status.ShouldBe("unavailable");
        var latest = (await player.SendAsync(LatestArcade)).ShouldBeOk<GameResponse<GameIdDto>>();
        latest.Game.ShouldBeNull();
    }

    private static async Task<GameDto> ReadArcadeGame(GameApiClient player, Guid gameId)
    {
        var response = await player.SendAsync(ArcadeById(gameId));
        return response.ShouldBeOkGame<GameDto>();
    }

    private sealed record DisplayHintDto(DisplayWordDto DisplayWord, int Score, HintsInfoDto HintsInfo);

    private sealed record GuessHintDto(GuessOutcomeDto GuessOutcome, HintsInfoDto HintsInfo);

    private sealed record HintsInfoDto(int? RevealLetterHintsLeft, int NeighbourHintsLeft);
}
