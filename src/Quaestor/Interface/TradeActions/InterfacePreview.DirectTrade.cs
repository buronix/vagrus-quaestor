namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private bool requestedCaravanCargo;
    private bool requestedMarketCargo;

    /**
        <summary>Opens the appropriate native caravan and cargo market panels before starting a trade.</summary>
    */
    private void PrepareDirectTrade()
    {
        requestedCaravanCargo = false;
        requestedMarketCargo = false;
        if (!BaseUIEx.IsOpenMarketUI)
            caravan.OpenCaravanUI(true, MenuType.Market);
    }

    /**
        <summary>Returns the native market only when its required cargo controls are ready.</summary>
    */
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
