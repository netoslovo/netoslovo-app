using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using WordoGuessr.API.BuildingBlocks.ProblemDetails;

namespace WordoGuessr.Game.API.UseCases.SingleGames.Common;

internal static class SingleGameProblems
{
    public static ProblemHttpResult ActiveGameNotFound(Guid gameId) =>
        TypedResults.Problem(ProblemDetailsMapping.Create(
            StatusCodes.Status404NotFound,
            "Active game was not found",
            $"Game '{gameId}' was not found for the current player or is no longer active.",
            "GameNotFound"));
}
