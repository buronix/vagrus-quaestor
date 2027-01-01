using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private const string ConciliatorSetting = "CheatConciliator";
    private const string BribeLabel = "Bribe reputation";
    private const int BribeCost = 5_000; // The wallet stores hundredths of a Bross.
    private const int BribeReputation = 100;
    private const string BribeWarning = "This cheat changes gameplay. The next game save will record the new balance and reputation.";
    private const int ConciliatorRowHeight = 65;
    private const int ConciliatorEmblemSize = 36;
    private static readonly string[] StandingNumerals = { "Ø", "I", "II", "III", "IV", "V" };
    private RectTransform conciliatorPage, conciliatorRows, conciliatorTooltip;
    private ScrollRect conciliatorScroll;
    private TMP_Text conciliatorStatus, conciliatorTooltipText;
    private List<ConciliatorFaction> displayedConciliatorFactions;
    private readonly List<(RectTransform Button, string Text)> bribeButtons = new();
    private (Faction Faction, IntPtr Caravan, float Expires, int NextFrame, bool Requested)? pendingFactionJournal;

    private readonly record struct ConciliatorFaction(string Id, string Name, int Reputation, int Tier, int BribeGain,
        string BribeUnavailable, bool CanOpenJournal);

    private void BuildConciliatorPage(RectTransform window)
    {
        displayedConciliatorFactions = null;
        bribeButtons.Clear();
        conciliatorPage = Rect("Conciliator", window);
        Place(conciliatorPage, 0, 0, 1, 1, 16, 16, -16, -91);
        conciliatorStatus = Label(conciliatorPage, "", 15, Blue);
        Place(conciliatorStatus.rectTransform, 0, 1, 1, 1, 16, -29, -16, 0);

        var header = OutlinedRow(conciliatorPage, "Faction headings");
        Place(header, 0, 1, 1, 1, 16, -61, -29, -30);
        Place(Label(header, "Faction", 15, Muted).rectTransform, 0, 0, .35f, 1, 12, 0);
        Place(Label(header, "Reputation", 15, Muted, TextAnchor.MiddleCenter).rectTransform, .35f, 0, .47f, 1);
        Place(Label(header, "Standing", 15, Muted, TextAnchor.MiddleCenter).rectTransform, .47f, 0, .59f, 1);
        conciliatorRows = Scroll(conciliatorPage, 65, 16, 0, out conciliatorScroll);
        conciliatorTooltip = Surface(conciliatorPage, "Conciliator tooltip", Ink, false);
        conciliatorTooltipText = Label(conciliatorTooltip, "", 15, Paper, TextAnchor.MiddleCenter);
        conciliatorTooltipText.enableWordWrapping = true;
        Place(conciliatorTooltipText.rectTransform, 0, 0, 1, 1, 10, 4, -10, -4);
        SetVisible(conciliatorTooltip, false);
    }

    /** <summary>Reads the native roster, including DLC availability and discovered secret factions.</summary> */
    private void RefreshConciliator()
    {
        var available = Faction.GetAvailableFactions();
        var factions = new List<(Faction Native, ConciliatorFaction Row)>();
        int cash = caravan.GetMoney();
        bool canOpenJournal = caravan.IsEnabledLeaderUI(false);
        for (int i = 0; available != null && i < available.Count; i++)
        {
            try
            {
                var faction = available[i];
                if (!CanShowConciliatorFaction(faction)) continue;
                int reputation = faction.GetReputation();
                int gain = GetBribeGain(reputation);
                factions.Add((faction, new ConciliatorFaction(faction.GetUID(), faction.GetName(), reputation,
                    faction.GetTier(), gain, BribeUnavailable(cash, gain), canOpenJournal)));
            }
            catch (Exception error) { ReportInterfaceReadError("reading a Conciliator faction", error); }
        }
        factions.Sort((left, right) => StringComparer.CurrentCultureIgnoreCase.Compare(left.Row.Name, right.Row.Name));
        var rows = factions.Select(faction => faction.Row).ToList();
        if (displayedConciliatorFactions == null || !displayedConciliatorFactions.SequenceEqual(rows))
        {
            float scroll = conciliatorScroll.verticalNormalizedPosition;
            ClearMarketRows(conciliatorRows);
            bribeButtons.Clear();
            for (int i = 0; i < factions.Count; i++)
                BuildConciliatorRow(factions[i].Native, factions[i].Row, i);
            conciliatorRows.sizeDelta = new Vector2(0, factions.Count * ConciliatorRowHeight);
            displayedConciliatorFactions = rows;
            if (!resetTradeScroll) conciliatorScroll.verticalNormalizedPosition = scroll;
            if (rows.Count == 0)
                conciliatorStatus.text = "No factions are available in this campaign.";
        }
    }

    private static bool CanShowConciliatorFaction(Faction faction) => faction != null && faction.IsAvailable() &&
        !faction.IsFlagOnly() && (!faction.IsSecretFaction() || faction.IsMet());

    private static int GetBribeGain(int reputation) => Math.Clamp(Faction.MaxReputation - reputation, 0, BribeReputation);

    private static string BribeUnavailable(int cash, int gain)
    {
        if (gain == 0) return "This faction is already at maximum reputation.";
        return cash < BribeCost ? "You need 50 Bross for this bribe." : null;
    }

    private void BuildConciliatorRow(Faction faction, ConciliatorFaction item, int index)
    {
        var row = OutlinedRow(conciliatorRows, "Conciliator faction");
        Place(row, 0, 1, 1, 1, 0, -(index + 1) * ConciliatorRowHeight + 2, 0, -index * ConciliatorRowHeight);
        var emblem = InlineSprite(row, "Faction emblem", ConciliatorEmblemSize);
        const int halfEmblem = ConciliatorEmblemSize / 2;
        Place(emblem.rectTransform.parent.GetComponent<RectTransform>(), 0, .5f, 0, .5f,
            12, -halfEmblem, 12 + ConciliatorEmblemSize, halfEmblem);
        LoadFactionIcon(faction, emblem, ConciliatorEmblemSize);
        Place(Label(row, item.Name, 17, Ink).rectTransform, 0, 0, .35f, 1, 12 + ConciliatorEmblemSize + 9, 0, -4, 0);
        var color = item.Reputation < 0 ? Red : item.Reputation > 0 ? Green : Ink;
        Place(Label(row, item.Reputation.ToString("+0;-0;0"), 17, color, TextAnchor.MiddleCenter).rectTransform,
            .35f, 0, .47f, 1);

        var standing = Rect("Current faction standing", row);
        Place(standing, .47f, 0, .59f, 1);
        bool negative = item.Tier < 0 || (item.Tier == 0 && item.Reputation < 0);
        // The native sprite includes the dark center. Draw the same diamond and tier with an open center on parchment.
        var rim = Rect("Standing diamond", standing);
        Place(rim, .5f, .5f, .5f, .5f, -14, -14, 14, 14);
        rim.localRotation = Quaternion.Euler(0, 0, 45);
        var tint = negative ? Red : new Color(.50f, .35f, .10f);
        DrawOutline(rim, tint, 1.4f);
        int magnitude = Math.Abs(item.Tier);
        string numeral = magnitude < StandingNumerals.Length ? StandingNumerals[magnitude] : magnitude.ToString();
        var tier = Label(standing, numeral, magnitude == 3 ? 17 : 19, tint, TextAnchor.MiddleCenter);
        Place(tier.rectTransform, 0, 0, 1, 1);

        const string journalLabel = "Faction Journal";
        var journal = Button(row, journalLabel, () => OpenFactionJournal(item.Id));
        float right = 8 + FitActionButton(journal, journalLabel, 16, 29, 8);
        journal.GetComponent<Button>().interactable = item.CanOpenJournal;
        var bribe = Button(row, BribeLabel, () => ConfirmFactionBribe(item.Id));
        FitActionButton(bribe, BribeLabel, 16, 29, right + 8);
        bribe.GetComponent<Button>().interactable = item.BribeUnavailable == null;
        string offer = item.BribeGain > 0 ? $"Pay 50 Bross to gain {item.BribeGain} reputation with this faction." : "Bribe costs 50 Bross.";
        bribeButtons.Add((bribe, offer + " " + BribeWarning + (item.BribeUnavailable == null ? "" : "\n" + item.BribeUnavailable)));
    }

    private void UpdateConciliatorTooltip()
    {
        if (conciliatorTooltip == null) return;
        var pointer = Input.mousePosition;
        if (!quaestoriumOpen || tradeTab != TradeTab.Conciliator || RouteLibraryModal ||
            !RectTransformUtility.RectangleContainsScreenPoint(conciliatorScroll.viewport, pointer))
        {
            SetVisible(conciliatorTooltip, false);
            return;
        }
        foreach (var (button, text) in bribeButtons)
        {
            if (!RectTransformUtility.RectangleContainsScreenPoint(button, pointer)) continue;
            conciliatorTooltipText.text = text;
            var bounds = conciliatorPage.rect;
            var top = conciliatorPage.InverseTransformPoint(button.TransformPoint(new Vector3(button.rect.center.x, button.rect.yMax)));
            float width = Mathf.Min(402, bounds.width);
            float left = Mathf.Clamp(top.x - width / 2, bounds.xMin, bounds.xMax - width) - bounds.xMin;
            float bottom = top.y - bounds.yMin + 7;
            float height = Mathf.Ceil(conciliatorTooltipText.GetPreferredValues(text, width - 20, float.PositiveInfinity).y) + 12;
            Place(conciliatorTooltip, 0, 0, 0, 0, left, bottom, left + width, bottom + height);
            conciliatorTooltip.SetAsLastSibling();
            SetVisible(conciliatorTooltip, true);
            return;
        }
        SetVisible(conciliatorTooltip, false);
    }

    private bool CanUseConciliator() => quaestoriumOpen && tradeTab == TradeTab.Conciliator &&
        !TradeRefreshInProgress && !NativeModalIsOpen(caravan) && ReadMenuToggle(ConciliatorSetting);

    private static Faction FindConciliatorFaction(string id)
    {
        var factions = Faction.GetAvailableFactions();
        for (int i = 0; factions != null && i < factions.Count; i++)
        {
            var faction = factions[i];
            if (faction != null && faction.GetUID() == id && CanShowConciliatorFaction(faction)) return faction;
        }
        return null;
    }

    private void ConfirmFactionBribe(string id)
    {
        if (!CanUseConciliator() || RouteLibraryModal) return;
        var faction = FindConciliatorFaction(id);
        if (faction == null) return;
        int gain = GetBribeGain(faction.GetReputation());
        if (BribeUnavailable(caravan.GetMoney(), gain) != null) return;
        string cost = caravan.FormatMoney(BribeCost, false, false, 3);
        string message = $"Pay {cost} Bross to gain {gain} reputation with {faction.GetName()}?\n\n{BribeWarning}";
        IntPtr campaign = caravan.Pointer;
        OpenRouteConfirmation("Confirm bribe", message, () => ApplyFactionBribe(id, campaign, gain), null, richText: true);
    }

    /** <summary>Applies an exact, confirmed payment and changes only the target reputation through the game API.</summary> */
    private void ApplyFactionBribe(string id, IntPtr campaign, int confirmedGain)
    {
        if (!CanUseConciliator() || caravan.Pointer != campaign) return;
        var faction = FindConciliatorFaction(id);
        if (faction == null) return;
        int cash = caravan.GetMoney(), reputation = faction.GetReputation();
        int gain = GetBribeGain(reputation);
        var unavailable = BribeUnavailable(cash, gain);
        if (unavailable == null && gain != confirmedGain)
            unavailable = "This faction's reputation changed. Review the bribe again.";
        if (unavailable != null)
        {
            conciliatorStatus.text = unavailable;
            return;
        }

        try
        {
            caravan.MoneyToCurrency(out int changer, out int lyrg, out int bross, BribeCost);
            if (bross != 50 || lyrg != 0 || changer != 0)
                throw new InvalidOperationException("The native currency conversion did not yield 50 Bross.");
            caravan.AddMoney(-BribeCost, false);
            if (caravan.GetMoney() != cash - BribeCost) throw new InvalidOperationException("The game did not debit the expected amount.");
            faction.SetReputation(reputation + gain, false);
            if (faction.GetReputation() != reputation + gain)
                throw new InvalidOperationException("The game did not apply the expected reputation.");
            conciliatorStatus.text = $"{faction.GetName()}: +{gain} reputation.";
            log.LogInfo($"QUAESTOR_CONCILIATOR faction={id} reputation={reputation}->{faction.GetReputation()} tier={faction.GetTier()} balance={cash}->{caravan.GetMoney()}");
        }
        catch (Exception error)
        {
            ReportInterfaceReadError("applying a Conciliator bribe", error);
            try
            {
                if (faction.GetReputation() != reputation) faction.SetReputation(reputation, false);
                int refund = cash - caravan.GetMoney();
                if (refund > 0) caravan.AddMoney(refund, false);
                conciliatorStatus.text = faction.GetReputation() == reputation && caravan.GetMoney() == cash
                    ? "The bribe could not be completed. Your balance and reputation were restored."
                    : "The bribe could not be completed. Check your balance and reputation before saving.";
            }
            catch (Exception restoreError)
            {
                ReportInterfaceReadError("restoring an incomplete Conciliator bribe", restoreError);
                conciliatorStatus.text = "The bribe could not be completed. Check your balance and reputation before saving.";
            }
        }
        try { RefreshNativeBribeBalance(); }
        catch (Exception error) { ReportInterfaceReadError("refreshing the native HUD after a bribe", error); }
        nextTradeRefresh = 0;
        RefreshConciliator();
    }

    /** <summary>Refreshes both native headers that can show the campaign balance after a bribe.</summary> */
    private void RefreshNativeBribeBalance()
    {
        // The large sticky bar owns a different money label from MiniCaravanUI.
        string balance = caravan.FormatMoney(caravan.GetMoney(), true, true, 3);
        var displays = UnityEngine.Object.FindObjectsOfType<Vagrus.UI.StickyUIValueDisplay>();
        int refreshed = 0;
        for (int i = 0; displays != null && i < displays.Length; i++)
        {
            var money = displays[i]?.money;
            if (money == null) continue;
            money.text = balance;
            refreshed++;
        }
        caravan.miniCaravanUI?.UpdateValues();
        log.LogInfo($"QUAESTOR_CONCILIATOR refreshed sticky balance labels={refreshed}");
    }

    private void OpenFactionJournal(string id)
    {
        if (!CanUseConciliator() || RouteLibraryModal || !caravan.IsEnabledLeaderUI(false)) return;
        var faction = FindConciliatorFaction(id);
        if (faction == null) return;
        try
        {
            CloseTradePlanForNativeUi();
            if (!caravan.IsOpenLeaderUI()) caravan.OpenLeaderUI(false);
            pendingFactionJournal = (faction, caravan.Pointer, Time.unscaledTime + 2, Time.frameCount + 2, false);
        }
        catch (Exception error) { ReportInterfaceReadError("opening the faction journal", error); }
    }

    private void FinishFactionJournalSelection()
    {
        if (pendingFactionJournal is not { } pending) return;
        if (caravan.Pointer != pending.Caravan)
        {
            pendingFactionJournal = null;
            return;
        }
        if (Time.unscaledTime >= pending.Expires)
        {
            pendingFactionJournal = null;
            log.LogWarning($"QUAESTOR_CONCILIATOR journal selection timed out faction={pending.Faction.GetUID()} requested={pending.Requested}");
            return;
        }
        if (Time.frameCount < pending.NextFrame || !caravan.IsOpenLeaderUI() || caravan.leaderUI is not { } leader) return;
        try
        {
            if (pending.Requested && leader.IsFactionsTab() && leader.selectedFaction?.Pointer == pending.Faction.Pointer)
            {
                pendingFactionJournal = null;
                log.LogDebug($"QUAESTOR_CONCILIATOR opened faction journal {pending.Faction.GetUID()}");
            }
            else if (!pending.Requested)
            {
                pendingFactionJournal = (pending.Faction, pending.Caravan, pending.Expires, Time.frameCount + 1, true);
                leader.OpenFaction(pending.Faction);
            }
        }
        catch (Exception error)
        {
            pendingFactionJournal = null;
            ReportInterfaceReadError("selecting a faction in the native journal", error);
        }
    }
}
