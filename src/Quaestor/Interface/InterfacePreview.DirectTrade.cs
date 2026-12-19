namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private bool requestedCaravanCargo;
    private bool requestedMarketCargo;

    private void PrepareDirectTrade()
    {
        requestedCaravanCargo = false;
        requestedMarketCargo = false;
        if (!BaseUIEx.IsOpenMarketUI)
            caravan.OpenCaravanUI(true, MenuType.Market);
    }

    private MarketUI ReadyDirectTradeMarket()
    {
        if (!BaseUIEx.IsOpenMarketUI || BaseUIEx.MarketUI is not { } market) return null;

        // Native cargo trades need the caravan's Cargo tab as well as the market's Cargo category.
        if (!BaseUIEx.IsOpenCargoUI)
        {
            if (!requestedCaravanCargo && caravan.IsEnabledCargoUI() && caravan.cargoUI is { } cargo)
            {
                requestedCaravanCargo = true;
                cargo.SelectTab();
            }
            return null;
        }

        if (market.category == MarketCategory.Cargo) return market;
        if (!requestedMarketCargo)
        {
            requestedMarketCargo = true;
            market.ButtonCargo(true);
        }
        return null;
    }
}
