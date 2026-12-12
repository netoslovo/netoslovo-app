using Microsoft.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore;
using WordoGuessr.API.BuildingBlocks.DbContextCommon;
using WordoGuessr.Game.App.Abstractions;

namespace WordoGuessr.Game.Infra;

internal sealed class UnitOfWork : IGameStoreUnitOfWork
{
    private readonly IDbContextOutbox<GameDbContext> _dbContextOutbox;

    public UnitOfWork(IDbContextOutbox<GameDbContext> dbContextOutbox)
    {
        _dbContextOutbox = dbContextOutbox;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _dbContextOutbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // EF Core reports optimistic concurrency conflicts separately from SaveChanges failures.
            throw PersistenceExceptionsMapper.MapToPersistenceException(ex);
        }
    }
}
