using Behind.Common;
using Microsoft.EntityFrameworkCore.Storage;

namespace Behind.Common.Database;

public sealed class DatabaseTransactionScope : IAsyncDisposable
{
    private readonly Option<IDbContextTransaction> activeTransaction;
    private readonly Option<IDbContextTransaction> ownedTransaction;

    internal DatabaseTransactionScope(
        Option<IDbContextTransaction> activeTransaction,
        Option<IDbContextTransaction> ownedTransaction)
    {
        this.activeTransaction = activeTransaction;
        this.ownedTransaction = ownedTransaction;
    }

    public bool OwnsTransaction => ownedTransaction.Match(() => false, _ => true);

    public bool IsAmbient => !OwnsTransaction;

    public Task CommitAsync(CancellationToken cancellationToken = default) =>
        ownedTransaction.Match(
            () => Task.CompletedTask,
            transaction => transaction.CommitAsync(cancellationToken));

    public Task RollbackAsync(CancellationToken cancellationToken = default) =>
        ownedTransaction.Match(
            () => Task.CompletedTask,
            transaction => transaction.RollbackAsync(cancellationToken));

    public Task CreateSavepointAsync(string name, CancellationToken cancellationToken = default) =>
        OwnsTransaction
            ? Task.CompletedTask
            : activeTransaction.Match(
                () => throw new InvalidOperationException("No active database transaction exists."),
                transaction => transaction.CreateSavepointAsync(name, cancellationToken));

    public Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken = default) =>
        OwnsTransaction
            ? Task.CompletedTask
            : activeTransaction.Match(
                () => throw new InvalidOperationException("No active database transaction exists."),
                transaction => transaction.RollbackToSavepointAsync(name, cancellationToken));

    public Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken = default) =>
        OwnsTransaction
            ? Task.CompletedTask
            : activeTransaction.Match(
                () => throw new InvalidOperationException("No active database transaction exists."),
                transaction => transaction.ReleaseSavepointAsync(name, cancellationToken));

    public ValueTask DisposeAsync() =>
        ownedTransaction.Match(
            () => ValueTask.CompletedTask,
            transaction => transaction.DisposeAsync());
}
