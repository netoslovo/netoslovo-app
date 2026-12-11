namespace WordoGuessr.Game.Tests.Api;

internal sealed record GameApiRoute(HttpMethod Method, string Path);

internal static class GameApiRoutes
{
    private const string Prefix = "/api/games";
    private const string Single = Prefix + "/single";
    private const string Arcade = Single + "/arcade";
    private const string Daily = Single + "/daily";
    private const string Admin = Prefix + "/admin/daily";

    public static readonly GameApiRoute Difficulties = new(HttpMethod.Get, Prefix + "/dictionaries/difficulties");

    public static readonly GameApiRoute CreateArcade = new(HttpMethod.Post, Arcade);
    public static GameApiRoute ArcadeById(Guid gameId) => new(HttpMethod.Get, $"{Arcade}/{gameId}");
    public static readonly GameApiRoute LatestArcade = new(HttpMethod.Get, Arcade + "/latest-active");
    public static readonly GameApiRoute ArcadeHistory = new(HttpMethod.Get, Arcade);

    public static readonly GameApiRoute StartToday = new(HttpMethod.Post, Daily + "/today");
    public static readonly GameApiRoute TodayGame = new(HttpMethod.Get, Daily + "/today");
    public static GameApiRoute StartForDay(DateOnly day) => new(HttpMethod.Post, $"{Daily}/{FormatDay(day)}");
    public static GameApiRoute GameForDay(DateOnly day) => new(HttpMethod.Get, $"{Daily}/{FormatDay(day)}");
    public static readonly GameApiRoute DailyHistory = new(HttpMethod.Get, Daily);

    public static GameApiRoute Guess(Guid gameId) => new(HttpMethod.Post, $"{Single}/{gameId}/guesses");
    public static GameApiRoute Surrender(Guid gameId) => new(HttpMethod.Post, $"{Single}/{gameId}/surrender");
    public static GameApiRoute WordLength(Guid gameId) => new(HttpMethod.Post, $"{Single}/{gameId}/hints/word-length");
    public static GameApiRoute RandomLetter(Guid gameId) => new(HttpMethod.Post, $"{Single}/{gameId}/hints/random-letter");
    public static GameApiRoute HalfwayWord(Guid gameId) => new(HttpMethod.Post, $"{Single}/{gameId}/hints/reveal-halfway-word");

    public static GameApiRoute Share(Guid gameId) => new(HttpMethod.Post, SharePath(gameId));
    public static GameApiRoute GetShare(Guid gameId) => new(HttpMethod.Get, SharePath(gameId));
    public static GameApiRoute SharedGame(Guid publicId) => new(HttpMethod.Get, $"{Daily}/shared/{publicId}");
    public static GameApiRoute Unshare(Guid gameId) => new(HttpMethod.Delete, SharePath(gameId));

    public static GameApiRoute DailyStats(DateOnly day) => new(HttpMethod.Get, $"{Daily}/{FormatDay(day)}/stats");
    public static GameApiRoute DailyPlayerStats(DateOnly day) => new(HttpMethod.Get, $"{Daily}/{FormatDay(day)}/stats/player");
    public static readonly GameApiRoute PlayerStreak = new(HttpMethod.Get, Daily + "/stats/player/streak");
    public static readonly GameApiRoute CurrentStreakTop = new(HttpMethod.Get, Daily + "/stats/streak/current/top");
    public static readonly GameApiRoute LongestStreakTop = new(HttpMethod.Get, Daily + "/stats/streak/longest/top");
    public static readonly GameApiRoute ArcadeTop = new(HttpMethod.Get, Arcade + "/stats/players/top");

    public static readonly GameApiRoute Schedule = new(HttpMethod.Get, Admin + "/schedule");
    public static readonly GameApiRoute UnassignedDays = new(HttpMethod.Get, Admin + "/schedule/unassigned/count");
    public static readonly GameApiRoute ApprovedUnassignedSources = new(HttpMethod.Get, Admin + "/sources/approved-unassigned/count");
    public static readonly GameApiRoute SourceReviews = new(HttpMethod.Get, Admin + "/sources/reviews");
    public static GameApiRoute AssignSource(DateOnly day, long approvedSourceId) =>
        new(HttpMethod.Put, FormattableString.Invariant($"{Admin}/schedule/{day:yyyy-MM-dd}/source/{approvedSourceId}"));

    public static GameApiRoute UnassignSource(DateOnly day) => new(HttpMethod.Delete, $"{Admin}/schedule/{FormatDay(day)}/source");
    public static readonly GameApiRoute AutoAssign = new(HttpMethod.Post, Admin + "/sources/auto-assign");
    public static readonly GameApiRoute SourceByWord = new(HttpMethod.Get, Admin + "/sources/by-word");
    public static readonly GameApiRoute UnreviewedSource = new(HttpMethod.Get, Admin + "/sources/unreviewed/random-id");
    public static GameApiRoute SourceForReview(long sourceId) =>
        new(HttpMethod.Get, FormattableString.Invariant($"{Admin}/sources/{sourceId}/for-review"));

    public static GameApiRoute ReviewSource(long sourceId) =>
        new(HttpMethod.Put, FormattableString.Invariant($"{Admin}/sources/{sourceId}/review"));

    private static string FormatDay(DateOnly day) => FormattableString.Invariant($"{day:yyyy-MM-dd}");

    private static string SharePath(Guid gameId) => $"{Daily}/{gameId}/share";
}
