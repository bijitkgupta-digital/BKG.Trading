using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Applications.Contracts;

public interface ITradingRepository
{
    Task<IReadOnlyList<ETF>> LoadETFMasterAsync(CancellationToken cancellationToken = default);
    Task SaveETFMasterAsync(IReadOnlyCollection<ETF> etfs, CancellationToken cancellationToken = default);
}
