namespace Zapper_Technical_Test.Payments.Application.Interfaces
{
    public interface IUnitOfWork
    {
        Task ExecuteInTransactionAsync(
            Func<Task> operation,
            CancellationToken cancellationToken);

        Task SaveChangesAsync(
            CancellationToken cancellationToken);

        /// <summary>Discards tracked entities after a failed save.</summary>
        void ClearTracking();
    }
}
