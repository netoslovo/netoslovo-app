using System.Net;
using Shouldly;
using WordoGuessr.Testing.Common.PostgreSql;
using Xunit;
using static WordoGuessr.Game.Tests.Api.GameApiRoutes;

namespace WordoGuessr.Game.Tests.Api;

public sealed class DailyGameAdminApiTests : GameApiTest
{
    public DailyGameAdminApiTests(PostgreSqlAssemblyFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task GetDailySource_WhenUnreviewed_ShouldExposeWordAndNeighbours()
    {
        // ARRANGE
        var sourceId = await AddSource(SecretWord);
        using var admin = await CreateAdminClient();
        var wordQuery = $"?word={Uri.EscapeDataString(SecretWord)}";

        // ACT
        var unreviewed = (await admin.SendAsync(UnreviewedSource, "?difficultyCode=easy")).ShouldBeOk<UnreviewedSourceIdDto>();
        var source = (await admin.SendAsync(SourceForReview(sourceId), "?closestWordsCount=2"))
            .ShouldBeOk<SourceForReviewDto>();
        var review = (await admin.SendAsync(SourceByWord, wordQuery)).ShouldBeOk<SourceReviewDto>();

        // ASSERT
        unreviewed.GameSourceId.ShouldBe(sourceId);
        source.GameSource.Word.ShouldBe(SecretWord);
        source.ClosestWords.ShouldBe(["груша", "слива"]);
        review.GameSource.GameSourceId.ShouldBe(sourceId);
        review.Approved.ShouldBeNull();
    }

    [Fact]
    public async Task GetSourceForReview_WhenSourceIsMissing_ShouldReturnNotFound()
    {
        // ARRANGE
        const long missingSourceId = 99;
        using var admin = await CreateAdminClient();

        // ACT
        var response = await admin.SendAsync(SourceForReview(missingSourceId), "?closestWordsCount=2");

        // ASSERT
        response.ShouldBeProblem(HttpStatusCode.NotFound, "GameSourceNotFound");
    }

    [Fact]
    public async Task ReviewSource_WhenApproved_ShouldAddToApprovedSources()
    {
        // ARRANGE
        var sourceId = await AddSource(SecretWord);
        using var admin = await CreateAdminClient();
        var wordQuery = $"?word={Uri.EscapeDataString(SecretWord)}";

        // ACT
        var response = await admin.SendAsync(ReviewSource(sourceId), body: new { approved = true });
        var review = (await admin.SendAsync(SourceByWord, wordQuery)).ShouldBeOk<SourceReviewDto>();
        var approvedCount = (await admin.SendAsync(ApprovedUnassignedSources)).ShouldBeOk<int>();

        // ASSERT
        response.ShouldHaveStatus(HttpStatusCode.OK);
        review.Approved.ShouldBe(true);
        approvedCount.ShouldBe(1);
    }

    [Fact]
    public async Task ReviewSource_WhenRejected_ShouldAppearInRejectedReviews()
    {
        // ARRANGE
        using var admin = await CreateAdminClient();
        await AddApprovedSource(admin, SecretWord);
        var sourceId = await AddSource("груша");

        // ACT
        var response = await admin.SendAsync(ReviewSource(sourceId), body: new { approved = false });
        var nextUnreviewed = (await admin.SendAsync(UnreviewedSource, "?difficultyCode=easy")).ShouldBeOk<UnreviewedSourceIdDto>();
        var reviews = (await admin.SendAsync(SourceReviews, "?skip=0&take=1&approvedFilter=false")).ShouldBeOk<SourceReviewsDto>();

        // ASSERT
        response.ShouldHaveStatus(HttpStatusCode.OK);
        nextUnreviewed.GameSourceId.ShouldBeNull();
        reviews.HasMore.ShouldBeFalse();
        var rejected = reviews.Reviews.ShouldHaveSingleItem();
        rejected.Approved.ShouldBe(false);
        rejected.GameSource.GameSourceId.ShouldBe(sourceId);
    }

    [Fact]
    public async Task AutoAssign_WhenApprovedSourcesAreInsufficient_ShouldLeaveDaysUnassigned()
    {
        // ARRANGE
        var futureRange = RangeQuery(Today.AddDays(1), Today.AddDays(2));
        using var admin = await CreateAdminClient();
        await AddApprovedSource(admin, "слива");

        // ACT
        var assignTooMany = await admin.SendAsync(AutoAssign, futureRange);
        var emptyDays = (await admin.SendAsync(UnassignedDays, futureRange)).ShouldBeOk<int>();

        // ASSERT
        assignTooMany.ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "NotEnoughApprovedSources");
        emptyDays.ShouldBe(2);
    }

    [Fact]
    public async Task AssignSource_OnFutureDay_ShouldAddSourceToSchedule()
    {
        // ARRANGE
        var yesterday = Today.AddDays(-1);
        var tomorrow = Today.AddDays(1);
        using var admin = await CreateAdminClient();
        await ScheduleDailyWord(admin, Today, SecretWord);
        await ScheduleDailyWord(admin, yesterday, "груша");
        var availableSourceId = await AddApprovedSource(admin, "слива");

        // ACT
        var assign = await admin.SendAsync(AssignSource(tomorrow, availableSourceId));
        var afterAssignment = (await admin.SendAsync(Schedule, RangeQuery(yesterday, tomorrow) + "&skip=0&take=3"))
            .ShouldBeOk<ScheduleDto>();

        // ASSERT
        assign.ShouldHaveStatus(HttpStatusCode.OK);
        afterAssignment.Schedules.Select(day => day.Locked).ShouldBe([false, true, true]);
        afterAssignment.Schedules[0].GameSource.ShouldNotBeNull().GameSourceId.ShouldBe(availableSourceId);
    }

    [Fact]
    public async Task UnassignSource_OnFutureDay_ShouldRemoveSourceFromSchedule()
    {
        // ARRANGE
        var tomorrow = Today.AddDays(1);
        var futureRange = RangeQuery(tomorrow, Today.AddDays(2));
        using var admin = await CreateAdminClient();
        await ScheduleDailyWord(admin, tomorrow, SecretWord);

        // ACT
        var unassign = await admin.SendAsync(UnassignSource(tomorrow));
        var afterRemoval = (await admin.SendAsync(Schedule, futureRange + "&skip=0&take=2")).ShouldBeOk<ScheduleDto>();

        // ASSERT
        unassign.ShouldHaveStatus(HttpStatusCode.OK);
        afterRemoval.Schedules.Where(day => day.GameSource is not null).ShouldBeEmpty();
    }

    [Fact]
    public async Task AutoAssign_WhenRangeIncludesLockedDay_ShouldFillOnlyEmptyDay()
    {
        // ARRANGE
        var tomorrow = Today.AddDays(1);
        var range = RangeQuery(Today, tomorrow);
        var futureRange = RangeQuery(tomorrow, Today.AddDays(2));
        using var admin = await CreateAdminClient();
        var todaySourceId = await ScheduleDailyWord(admin, Today, SecretWord);
        var availableSourceId = await AddApprovedSource(admin, "слива");

        // ACT
        var autoAssign = await admin.SendAsync(AutoAssign, range);
        var unassignedDays = (await admin.SendAsync(UnassignedDays, futureRange)).ShouldBeOk<int>();
        var unassignedSources = (await admin.SendAsync(ApprovedUnassignedSources)).ShouldBeOk<int>();
        var schedule = (await admin.SendAsync(Schedule, range + "&skip=0&take=2")).ShouldBeOk<ScheduleDto>();

        // ASSERT
        autoAssign.ShouldHaveStatus(HttpStatusCode.OK);
        unassignedDays.ShouldBe(1);
        unassignedSources.ShouldBe(0);
        schedule.Schedules.Select(day => day.GameSource?.GameSourceId).ShouldBe([availableSourceId, todaySourceId]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task AssignSource_OnLockedDay_ShouldKeepOriginalSource(int dayOffset)
    {
        // ARRANGE
        var day = Today.AddDays(dayOffset);
        using var admin = await CreateAdminClient();
        var originalSourceId = await ScheduleDailyWord(admin, day, SecretWord);
        var replacementSourceId = await AddApprovedSource(admin, "слива");

        // ACT
        var response = await admin.SendAsync(AssignSource(day, replacementSourceId));
        var schedule = (await admin.SendAsync(Schedule, RangeQuery(day, day) + "&skip=0&take=1")).ShouldBeOk<ScheduleDto>();

        // ASSERT
        response.ShouldBeProblem(HttpStatusCode.Conflict, "DayFromPastLocked");
        schedule.Schedules.ShouldHaveSingleItem().GameSource.ShouldNotBeNull().GameSourceId.ShouldBe(originalSourceId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task UnassignSource_OnLockedDay_ShouldKeepSourceAssigned(int dayOffset)
    {
        // ARRANGE
        var day = Today.AddDays(dayOffset);
        using var admin = await CreateAdminClient();
        var sourceId = await ScheduleDailyWord(admin, day, SecretWord);

        // ACT
        var response = await admin.SendAsync(UnassignSource(day));
        var schedule = (await admin.SendAsync(Schedule, RangeQuery(day, day) + "&skip=0&take=1")).ShouldBeOk<ScheduleDto>();

        // ASSERT
        response.ShouldBeProblem(HttpStatusCode.Conflict, "DayFromPastLocked");
        schedule.Schedules.ShouldHaveSingleItem().GameSource.ShouldNotBeNull().GameSourceId.ShouldBe(sourceId);
    }

    [Fact]
    public async Task ReviewSource_WhenAssignedToLockedDay_ShouldRejectDisapproval()
    {
        // ARRANGE
        using var admin = await CreateAdminClient();
        var todaySourceId = await ScheduleDailyWord(admin, Today, SecretWord);

        // ACT
        var reject = await admin.SendAsync(ReviewSource(todaySourceId), body: new { approved = false });
        var schedule = (await admin.SendAsync(Schedule, RangeQuery(Today, Today) + "&skip=0&take=1"))
            .ShouldBeOk<ScheduleDto>();

        // ASSERT
        reject.ShouldBeProblem(HttpStatusCode.Conflict, "AlreadyAssignedToGameLocked");
        schedule.Schedules.ShouldHaveSingleItem().GameSource.ShouldNotBeNull().GameSourceId.ShouldBe(todaySourceId);
    }

    [Fact]
    public async Task ManageDailySourcesAndSchedule_WithoutGamePermissions_ShouldRejectRequests()
    {
        // ARRANGE
        using var guest = CreateGuestClient();
        using var player = await CreatePlayerClient();
        var range = RangeQuery(Today, Today.AddDays(1));
        var requests = new (GameApiRoute Route, string? Query, object? Body)[]
        {
            (Schedule, range + "&skip=0&take=2", null),
            (UnassignedDays, range, null),
            (ApprovedUnassignedSources, null, null),
            (SourceReviews, "?skip=0&take=1", null),
            (AssignSource(Today, approvedSourceId: 1), null, null),
            (UnassignSource(Today), null, null),
            (AutoAssign, range, null),
            (SourceByWord, $"?word={Uri.EscapeDataString(SecretWord)}", null),
            (UnreviewedSource, "?difficultyCode=easy", null),
            (SourceForReview(1), "?closestWordsCount=2", null),
            (ReviewSource(1), null, new { approved = true })
        };

        foreach (var (route, query, body) in requests)
        {
            // ACT
            var anonymous = await guest.SendAsync(route, query, body);
            var authenticated = await player.SendAsync(route, query, body);

            // ASSERT
            anonymous.ShouldBeProblem(HttpStatusCode.Unauthorized);
            authenticated.ShouldBeProblem(HttpStatusCode.Forbidden);
        }
    }

    private async Task<long> AddApprovedSource(GameApiClient admin, string word)
    {
        var sourceId = await AddSource(word);
        (await admin.SendAsync(ReviewSource(sourceId), body: new { approved = true }))
            .ShouldHaveStatus(HttpStatusCode.OK);
        return sourceId;
    }

    private static string RangeQuery(DateOnly from, DateOnly to) => FormattableString.Invariant($"?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");

    private sealed record UnreviewedSourceIdDto(long? GameSourceId);

    private sealed record SourceDto(long GameSourceId, string Word);

    private sealed record SourceForReviewDto(SourceDto GameSource, string[] ClosestWords);

    private sealed record SourceReviewDto(SourceDto GameSource, bool? Approved);

    private sealed record SourceReviewsDto(SourceReviewDto[] Reviews, bool HasMore);

    private sealed record ScheduleDto(ScheduleDayDto[] Schedules);

    private sealed record ScheduleDayDto(SourceDto? GameSource, bool Locked);
}
