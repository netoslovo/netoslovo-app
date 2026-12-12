using System.Net;
using System.Text.Json;
using Shouldly;
using WordoGuessr.Testing.Common.PostgreSql;
using Xunit;
using static WordoGuessr.Game.Tests.Api.GameApiRoutes;

namespace WordoGuessr.Game.Tests.Api;

public sealed class GameApiContractTests : GameApiTest
{
    public GameApiContractTests(PostgreSqlAssemblyFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task GetDifficulties_ShouldExposeSupportedCodes()
    {
        // ARRANGE
        using var client = CreateGuestClient();

        // ACT
        var difficulties = (await client.SendAsync(Difficulties)).ShouldBeOk<DifficultyDto[]>();

        // ASSERT
        difficulties.Select(item => item.Code).ShouldBe(["easy", "medium", "hard", "impossible"], ignoreOrder: true);
    }

    [Fact]
    public async Task GetOpenApiDocument_ShouldDocumentProblemDetailsForGameErrors()
    {
        // ARRANGE
        using var client = CreateGuestClient();
        var responses = new (GameApiRoute Route, string Status)[]
        {
            (CreateArcade, "400"),
            (CreateArcade, "415"),
            (new GameApiRoute(HttpMethod.Post, "/api/games/single/daily/{gameId}/share"), "409"),
            (new GameApiRoute(HttpMethod.Post, "/api/games/single/{gameId}/guesses"), "422")
        };

        // ACT
        var openApi = (await client.SendAsync(HttpMethod.Get, "/openapi/v1.json")).ShouldBeOk<OpenApiDocumentDto>();

        // ASSERT
        foreach (var (route, status) in responses)
        {
            var operation = openApi.Paths[route.Path][route.Method.Method.ToLowerInvariant()];
            var content = operation.Responses[status].Content.ShouldNotBeNull();
            content.ShouldContainKey("application/problem+json", $"{route.Method} {route.Path} {status}");
        }
    }

    [Fact]
    public async Task CreateArcade_WithUnsupportedContentType_ShouldReturnProblemDetails()
    {
        // ARRANGE
        using var client = CreateGuestClient();

        // ACT
        var response = await client.SendAsync(CreateArcade.Method, CreateArcade.Path, new StringContent("difficultyCode=easy"));

        // ASSERT
        response.ShouldBeProblem(HttpStatusCode.UnsupportedMediaType);
    }

    [Fact]
    public async Task Get_UnknownApiRoute_ShouldReturnProblemDetails()
    {
        // ARRANGE
        using var client = CreateGuestClient();

        // ACT
        var response = await client.SendAsync(HttpMethod.Get, "/api/games/unknown-route");

        // ASSERT
        response.ShouldBeProblem(HttpStatusCode.NotFound);
    }

    private sealed record OpenApiDocumentDto(Dictionary<string, Dictionary<string, OpenApiOperationDto>> Paths);

    private sealed record OpenApiOperationDto(Dictionary<string, OpenApiResponseDto> Responses);

    private sealed record OpenApiResponseDto(Dictionary<string, JsonElement>? Content = null);
}
