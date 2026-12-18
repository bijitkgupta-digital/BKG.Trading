namespace BKG.Trading.Applications.Tests.Purchase
{
    public class GetPurchasePlanTests
    {
        [Fact]
        public void GetPurchasePlan_ShouldExcludeExistingHoldings()
        {
        }
        [Fact]
        public void GetPurchasePlan_ShouldExcludeOpenPositions()
        {
        }
        [Fact]
        public void PurchasePlan_ShouldExcludeEtfHoldings()
        {
        }
        [Fact]
        public void PurchasePlan_ShouldSkipStocks_WithInsufficientHistory()
        {
        }
        [Fact]
        public void PurchasePlan_ShouldSkipStocks_WithMissingPrice()
        {
        }
        [Fact]
        public void PurchasePlan_ShouldScoreCandidates()
        {
        }
        [Fact]
        public void PurchasePlan_ShouldExcludeCandidates_BelowMinimumScore()
        {
        }
        [Fact]
        public void PurchasePlan_ShouldSplitCashEqually()
        {
        }
        [Fact]
        public void PurchasePlan_ShouldCreateAllocationResults()
        {
        }
        [Fact]
        public void PurchasePlan_ShouldSkipZeroQuantityAllocations()
        {
        }
        [Fact]
        public void PurchasePlan_ShouldReturnEmpty_WhenNoCandidateQualifies()
        {
        }
        [Fact]
        public void PurchasePlan_ShouldUseAvailableCashFromPortfolio()
        {
        }
        [Fact]
        public void PurchasePlan_ShouldGeneratePlanForSpecifiedAccountOnly()
        {
        }
    }
}
