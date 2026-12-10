using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WordoGuessr.API.BuildingBlocks.CQRS;
using WordoGuessr.API.BuildingBlocks.ProblemDetails;
using WordoGuessr.API.BuildingBlocks.Security.CurrentPlayerAccessor;
using WordoGuessr.Common.Domain;
using WordoGuessr.Game.App.UseCases.SingleGames.Daily;
using WordoGuessr.Game.App.UseCases.SingleGames.Daily.StartToday;
using WordoGuessr.Game.Dto;

namespace WordoGuessr.Game.API.UseCases.SingleGames.Daily.StartToday;

public static class StartTodayDailyEndpoint
{
    public static IEndpointRouteBuilder MapStartTodayDailySingleGame(this IEndpointRouteBuilder group)
    {
        group.MapPost("/daily/today", Handle)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("StartTodayDailySingleGame");

        return group;
    }

    private static async Task<Results<Ok<GameDto>, ProblemHttpResult>> Handle(
        [FromServices] ICurrentPlayerAccessor currentPlayerAccessor,
        [FromServices] ICommandHandler<StartTodayDailyCommand, Result<GameDto, StartDailyError>> handler,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(currentPlayerAccessor);
        ArgumentNullException.ThrowIfNull(handler);

        var currentPlayer = currentPlayerAccessor.GetCurrentPlayer();
        var command = new StartTodayDailyCommand(currentPlayer.PlayerId);

        var result = await handler.Handle(command, ct);
        if (result.IsSuccess)
        {
            return TypedResults.Ok(result.Value);
        }

        return ToResult(result.Error);
    }

    private static ProblemHttpResult ToResult(StartDailyError error) =>
        error switch
        {
            StartDailyError.AlreadyHasActiveGame =>
                TypedResults.Problem(ProblemDetailsMapping.Create(
                    StatusCodes.Status409Conflict,
                    "Active game already exists",
                    "The current player already has an active game.",
                    error.ToString())),

            StartDailyError.ScheduleNotFound =>
                TypedResults.Problem(ProblemDetailsMapping.Create(
                    StatusCodes.Status404NotFound,
                    "Daily schedule not found",
                    "Daily schedule for today not found",
                    error.ToString())),

            _ => throw new ArgumentOutOfRangeException(nameof(error), error, null)
        };
}
