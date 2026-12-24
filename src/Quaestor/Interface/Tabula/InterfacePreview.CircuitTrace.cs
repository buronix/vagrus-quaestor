using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BepInEx;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    /**
        <summary>Writes the completed planner inputs and rows to the optional local reproduction file.</summary>
    */
    private void TraceTabulaSnapshot(TradePlanner.CircuitInput input, IReadOnlyList<TradePlanner.TradeRow> rows)
    {
        try
        {
            string directory = Path.Combine(Paths.BepInExRootPath, "quaestor");
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, "tabula-last.json");
            var snapshot = new
            {
                input.Day,
                input.Cash,
                input.FreeSlots,
                input.MarketStockLifetime,
                input.DeparturePurchases,
                input.DepartureSalePrices,
                input.Provisions,
                input.Cargo,
                input.Stops,
                Contracts = input.Contracts.Select((contract, index) => new
                {
                    Index = index,
                    contract.FactionName,
                    contract.FactionId,
                    contract.MarketId,
                    contract.Deadline,
                    contract.Payment,
                    contract.OtherRequirements,
                    contract.CanTurnInHere,
                    contract.Goods
                }),
                Offers = input.Offers.Select((offer, index) => new
                {
                    Index = index,
                    offer.FactionName,
                    offer.FactionId,
                    offer.Destination,
                    offer.Reward,
                    offer.Cargo,
                    offer.CanTake,
                    offer.Deadline,
                    offer.RouteDays,
                    offer.Reputation
                }),
                Rows = rows.Select(row => new
                {
                    row.StopIndex,
                    row.MarketId,
                    row.GoodsId,
                    row.Units,
                    row.Before,
                    row.Total,
                    row.TotalCash,
                    row.FreeMainSlots,
                    row.RankedProceeds,
                    row.PurchaseMarket,
                    row.Purchase,
                    AcceptedFaction = row.Accept?.FactionId,
                    DeliveryFaction = row.TurnIn?.FactionId
                })
            };
            string temporary = file + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(snapshot));
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception error) { ReportInterfaceReadError("saving the Tabula snapshot", error); }
    }
}
