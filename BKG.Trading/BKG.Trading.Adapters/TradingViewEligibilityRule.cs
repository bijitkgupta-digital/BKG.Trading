using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Adapters;

public sealed class TradingViewEligibilityRule
{
    private readonly TradingSettings _settings;

    public TradingViewEligibilityRule(TradingSettings settings)
    {
        _settings = settings;
    }

    public bool IsEligible(TradingViewStock stock)
    {
        if (!stock.ClosePrice.HasValue
            || !stock.Sma20.HasValue
            || stock.ClosePrice <= stock.Sma20)
        {
            return false;
        }

        if (!stock.Sma20.HasValue
            || !stock.Sma50.HasValue
            || stock.Sma20 <= stock.Sma50)
        {
            return false;
        }

        if (!stock.Sma50.HasValue
            || !stock.Sma100.HasValue
            || stock.Sma50 <= stock.Sma100)
        {
            return false;
        }

        if (!stock.Sma100.HasValue
            || !stock.Sma200.HasValue
            || stock.Sma100 <= stock.Sma200)
        {
            return false;
        }

        if (!stock.Rsi.HasValue || stock.Rsi >= _settings.TradingView.RsiMaximum)
        {
            return false;
        }

        if (!stock.Atr.HasValue || !stock.ClosePrice.HasValue)
        {
            return false;
        }

        decimal atrPct = (stock.Atr.Value / stock.ClosePrice.Value) * 100m;
        if (atrPct < _settings.TradingView.AtrPercentMinimum
            || atrPct > _settings.TradingView.AtrPercentMaximum)
        {
            return false;
        }

        if (!stock.ChangePercent.HasValue
            || stock.ChangePercent < _settings.TradingView.ChangePercentMinimum
            || stock.ChangePercent > _settings.TradingView.ChangePercentMaximum)
        {
            return false;
        }

        if (!stock.ClosePrice.HasValue || !stock.Sma200.HasValue)
        {
            return false;
        }

        decimal priceAboveSma200Pct =
            ((stock.ClosePrice.Value - stock.Sma200.Value) / stock.Sma200.Value) * 100m;

        return priceAboveSma200Pct >= _settings.TradingView.PriceAboveSma200PercentMinimum
            && priceAboveSma200Pct <= _settings.TradingView.PriceAboveSma200PercentMaximum;
    }
}
