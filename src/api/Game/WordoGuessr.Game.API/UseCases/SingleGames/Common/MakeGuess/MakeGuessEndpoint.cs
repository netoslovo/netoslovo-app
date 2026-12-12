using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WordoGuessr.API.BuildingBlocks.CQRS;
using WordoGuessr.API.BuildingBlocks.ProblemDetails;
using WordoGuessr.API.BuildingBlocks.Security.CurrentPlayerAccessor;
using WordoGuessr.Common.Domain;
using WordoGuessr.Game.App.UseCases.SingleGames.Common.MakeGuess;
using WordoGuessr.Game.Dto;

namespace WordoGuessr.Game.API.UseCases.SingleGames.Common.MakeGuess;

public static class MakeGuessEndpoint
{
    public static IEndpointRouteBuilder MapMakeGuessSingleGame(this IEndpointRouteBuilder group)
    {
        group.MapPost("/{gameId:guid}/guesses", Handle)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithName("SingleGameMakeGuess");

        return group;
    }

    private static async Task<Results<Ok<GuessOutcomeDto>, ProblemHttpResult>> Handle(
        [FromRoute] Guid gameId,
        [FromBody] MakeGuessRequest request,
        [FromServices] ICurrentPlayerAccessor currentPlayerAccessor,
        [FromServices] ICommandHandler<MakeGuessCommand, Result<GuessOutcomeDto, MakeGuessError>> handler,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(currentPlayerAccessor);
        ArgumentNullException.ThrowIfNull(handler);

        var currentPlayer = currentPlayerAccessor.GetCurrentPlayer();
        var command = new MakeGuessCommand(currentPlayer.PlayerId, gameId, request.Word);

        var result = await handler.Handle(command, ct);
        if (!result.IsSuccess)
        {
            return ToResult(result.Error, command);
        }

        return TypedResults.Ok(result.Value);
    }

    private static ProblemHttpResult ToResult(MakeGuessError error, MakeGuessCommand command) =>
        error switch
        {
            MakeGuessError.WordNotFound =>
                TypedResults.Problem(ProblemDetailsMapping.Create(
                    StatusCodes.Status404NotFound,
                    "Word was not found",
                    $"The word '{command.Word}' was not found in the dictionary.",
                    error.ToString())),

            MakeGuessError.GameNotFound => SingleGameProblems.ActiveGameNotFound(command.GameId),

            MakeGuessError.InvalidInput =>
                TypedResults.Problem(ProblemDetailsMapping.Create(
                    StatusCodes.Status422UnprocessableEntity,
                    "Guess is invalid",
                    "The provided word does not satisfy the game input rules.",
                    error.ToString())),

            MakeGuessError.GameFinished =>
                TypedResults.Problem(ProblemDetailsMapping.Create(
                    StatusCodes.Status409Conflict,
                    "Game is already finished",
                    $"Game '{command.GameId}' is finished and no longer accepts guesses.",
                    error.ToString())),

            MakeGuessError.GameStateChanged =>
                TypedResults.Problem(ProblemDetailsMapping.Create(
                    StatusCodes.Status409Conflict,
                    "Game state changed",
                    $"State of game '{command.GameId}' has been changed while processing the guess.",
                    error.ToString())),

            MakeGuessError.GameSourceNotFound =>
                TypedResults.Problem(ProblemDetailsMapping.Create(
                    StatusCodes.Status409Conflict,
                    "Game source was not found",
                    $"Source word of game '{command.GameId}' is no longer available, game has been cancelled.",
                    error.ToString())),

            MakeGuessError.WordsVersionChanged =>
                TypedResults.Problem(ProblemDetailsMapping.Create(
                    StatusCodes.Status409Conflict,
                    "Words version changed",
                    $"Dictionary version for game '{command.GameId}' has changed and current guesses were recalculated.",
                    error.ToString())),

            _ => throw new ArgumentOutOfRangeException(nameof(error), error, null)
        };
}
