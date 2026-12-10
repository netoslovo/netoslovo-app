namespace WordoGuessr.API.BuildingBlocks.Security.CurrentPlayerAccessor;

public sealed class CurrentPlayerUnauthorizedException : CurrentPlayerException
{
    public CurrentPlayerUnauthorizedException(string message)
        : base(message)
    {
    }
}
