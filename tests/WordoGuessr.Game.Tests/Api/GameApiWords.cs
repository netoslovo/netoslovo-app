using WordoGuessr.Common.Domain;
using WordoGuessr.Common.Domain.ValueObjects;
using WordoGuessr.Words.Contract;

namespace WordoGuessr.Game.Tests.Api;

internal sealed class GameApiWords : IWordsModule
{
    private static readonly string[] _words =
    [
        "яблоко", "груша", "слива", "вишня", "абрикос", "персик", "лимон", "банан",
        "арбуз", "дыня", "ягода", "крыжовник", "малина", "смородина", "клубника", "черника"
    ];

    public int Version { get; set; } = 1;
    public string? RemovedWord { get; set; }
    public Task<WordsData> LoadData(WordsDataRequest request, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var words = _words.Where(word => word != RemovedWord).Select(Word.Create).ToArray();
        ushort? totalWords = request.TotalWords is null ? null : (ushort)words.Length;

        var distancesRequest = request.DistancesToWords;
        var distances = distancesRequest is null
            ? null
            : GetDistances(distancesRequest, GetRankedWords(words, distancesRequest.SourceWord));

        var distanceRequest = request.DistanceToWord;
        var distance = distanceRequest is null
            ? null
            : GetDistance(distanceRequest, GetRankedWords(words, distanceRequest.SourceWord));

        var wordByDistanceRequest = request.WordByDistance;
        var wordByDistance = wordByDistanceRequest is null
            ? null
            : GetWordByDistance(wordByDistanceRequest, GetRankedWords(words, wordByDistanceRequest.SourceWord));

        var closestWordsRequest = request.ClosestWords;
        var closestWords = closestWordsRequest is null
            ? null
            : GetClosestWords(closestWordsRequest, GetRankedWords(words, closestWordsRequest.SourceWord));

        return Task.FromResult(new WordsData(Version, totalWords, distances, distance, wordByDistance, closestWords));
    }

    private Word[]? GetRankedWords(Word[] words, Word source)
    {
        if (!words.Contains(source))
        {
            return null;
        }

        var otherWords = words.Where(word => word != source);
        return [source, .. (Version == 1 ? otherWords : otherWords.Reverse())];
    }

    private static Result<WordDistance, WordPairDataErrorCode> GetDistance(
        RequestOperation.DistanceToWord request, Word[]? rankedWords)
    {
        if (rankedWords is null)
        {
            return Result<WordDistance, WordPairDataErrorCode>.Failure(WordPairDataErrorCode.SourceWordNotFound);
        }

        var distance = FindDistance(rankedWords, request.TargetWord);
        return distance is not null
            ? Result<WordDistance, WordPairDataErrorCode>.Success(new WordDistance(request.TargetWord, distance.Value))
            : Result<WordDistance, WordPairDataErrorCode>.Failure(WordPairDataErrorCode.TargetWordNotFound);
    }

    private static Result<IReadOnlyList<NullableDistance>, SourceWordDataErrorCode> GetDistances(
        RequestOperation.DistancesToWords request, Word[]? rankedWords) =>
        rankedWords is null
            ? Result<IReadOnlyList<NullableDistance>, SourceWordDataErrorCode>.Failure(SourceWordDataErrorCode.SourceWordNotFound)
            : Result<IReadOnlyList<NullableDistance>, SourceWordDataErrorCode>.Success(
                request.TargetWords.Select(word => new NullableDistance(word, FindDistance(rankedWords, word))).ToArray());

    private static Result<WordDistance, SourceWordDataErrorCode> GetWordByDistance(
        RequestOperation.WordByDistance request, Word[]? rankedWords)
    {
        if (rankedWords is null)
        {
            return Result<WordDistance, SourceWordDataErrorCode>.Failure(SourceWordDataErrorCode.SourceWordNotFound);
        }

        var distance = request.FuncOfTotalWordsCount((ushort)rankedWords.Length);
        return Result<WordDistance, SourceWordDataErrorCode>.Success(new WordDistance(rankedWords[distance], distance));
    }

    private static Result<IReadOnlyList<Word>, SourceWordDataErrorCode> GetClosestWords(
        RequestOperation.ClosestWords request, Word[]? rankedWords) =>
        rankedWords is null
            ? Result<IReadOnlyList<Word>, SourceWordDataErrorCode>.Failure(SourceWordDataErrorCode.SourceWordNotFound)
            : Result<IReadOnlyList<Word>, SourceWordDataErrorCode>.Success(
                rankedWords.Skip(1).Take(request.WordsCount).ToArray());

    private static ushort? FindDistance(Word[] rankedWords, Word word)
    {
        var index = Array.IndexOf(rankedWords, word);
        return index < 0 ? null : (ushort)index;
    }
}
