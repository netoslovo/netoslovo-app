using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace WordoGuessr.Game.Tests.Api;

internal sealed class GameApiClient : IDisposable
{
    private readonly HttpClient _client;

    public GameApiClient(HttpClient client)
    {
        _client = client;
    }

    public Task<GameApiResponse> SendAsync(GameApiRoute route, string? query = null, object? body = null) =>
        SendAsync(route.Method, route.Path + query, body is null ? null : JsonContent.Create(body));

    public async Task<GameApiResponse> SendAsync(HttpMethod method, string path, HttpContent? content = null)
    {
        var ct = TestContext.Current.CancellationToken;
        using var request = new HttpRequestMessage(method, path) { Content = content };
        using var response = await _client.SendAsync(request, ct);
        response.Headers.TryGetValues("X-Actor-Stamp", out var actor);
        return new GameApiResponse(
            response.StatusCode,
            response.Content.Headers.ContentType?.MediaType,
            actor?.Single(),
            await response.Content.ReadAsStringAsync(ct),
            $"{method} {path}");
    }

    public void Dispose() => _client.Dispose();
}

internal sealed record GameApiResponse(
    HttpStatusCode Status,
    string? MediaType,
    string? Actor,
    string Body,
    string Request)
{
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    public void ShouldHaveStatus(HttpStatusCode expected) =>
        Status.ShouldBe(expected, $"{Request} returned {Body}");

    public T ShouldBeOk<T>()
    {
        ShouldHaveStatus(HttpStatusCode.OK);
        MediaType.ShouldBe("application/json");
        return ReadBody<T>();
    }

    public TGame ShouldBeOkGame<TGame>() where TGame : class
    {
        var response = ShouldBeOk<GameResponse<TGame>>();
        return response.Game.ShouldNotBeNull($"{Request} returned {Body}");
    }

    public ProblemDetailsDto ShouldBeProblem(HttpStatusCode status)
    {
        ShouldHaveStatus(status);
        MediaType.ShouldBe("application/problem+json", $"{Request} returned {Body}");
        var problem = ReadBody<ProblemDetailsDto>();
        problem.Status.ShouldBe((int)status);
        return problem;
    }

    public void ShouldBeProblem(HttpStatusCode status, string code) =>
        ShouldBeProblem(status).Code.ShouldBe(code);

    private T ReadBody<T>() => JsonSerializer.Deserialize<T>(Body, _jsonOptions)
        ?? throw new JsonException($"{Request} returned a null response body.");
}

internal sealed record ProblemDetailsDto(int Status, string? Code = null, Dictionary<string, string[]>? Errors = null);
