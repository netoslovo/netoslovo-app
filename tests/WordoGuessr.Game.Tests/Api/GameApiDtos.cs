using System.Text.Json;

namespace WordoGuessr.Game.Tests.Api;

internal sealed record GameResponse<TGame>(TGame? Game) where TGame : class;

internal sealed record GamesPageDto<TGame>(TGame[] Games, bool HasMore);

internal sealed record GameIdDto(Guid Id);

internal sealed record DifficultyDto(string Code);

internal sealed record GameDto(
    Guid Id,
    DifficultyDto Difficulty,
    string GameState,
    GuessDto? CurrentGuess,
    GuessEntryDto[] AllGuesses,
    GameWordDto GameWord,
    int Score);

internal sealed record GuessOutcomeDto(string GuessStatus, GuessDto CurrentGuess, GuessEntryDto[] AllGuesses, int Score);

internal sealed record GuessDto(string Word, int Distance, string Source);

internal sealed record GuessEntryDto(GuessDto Guess);

internal sealed record GameWordDto(
    string Status,
    DisplayWordDto? DisplayWord = null,
    string? Word = null,
    string? SecretWordUnavailableReason = null,
    JsonElement SecretWord = default);

internal sealed record DisplayWordDto(DisplayWordCellDto[]? Cells);

internal sealed record DisplayWordCellDto(char? Value, bool Revealed);
