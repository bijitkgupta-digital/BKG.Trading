namespace BKG.Trading.Domain.Contract
{
    public interface IScreener
    {
        Task<IEnumerable<string>> GetSwingStockListAsync();
    }
}
