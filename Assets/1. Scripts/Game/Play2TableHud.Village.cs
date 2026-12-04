using Poker.Foundation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

internal sealed partial class Play2TableHud
{
    internal const float VillageBarHeight = 52f;
    private static readonly Color SeatIdle = Play2UGui.Hex("10191C9E");
    private static readonly Color SeatActing = Play2UGui.Hex("14292FEF");
    private static readonly Color SeatAwarded = Play2UGui.Hex("473F2BEA");
    private static readonly Color VillageTurn = Play2HudArt.MarketAccent;
    private static readonly Color AllInFill = Play2UGui.Hex("F3A487"), AllInInk = Play2UGui.Hex("351E1A");
    private static readonly Color WagerFill = Play2UGui.Hex("746042"), WagerInk = Play2UGui.Hex("FFF0D4");

    private bool village, themeChanged;
    private RectTransform topBar, potPanel, actionTray, phaseBadge;
    private Button leaveButton, settingsButton;
    private TextMeshProUGUI phase;
    private Image turnMarker;
    private Shadow potShadow;
    private readonly CanvasGroup[] seatVisibility = new CanvasGroup[4];

    private void BuildVillageChrome(TMP_FontAsset font)
    {
        topBar = Play2UGui.Panel("Market Table Header", root, Vector2.zero, Vector2.zero, Play2UGui.Hex("18201CF7"));
        topBar.SetAsFirstSibling();
        topBar.anchorMin = Vector2.up;
        topBar.anchorMax = Vector2.one;
        var rule = Play2UGui.Panel("Header Baseline", topBar, Vector2.zero, Vector2.zero, Play2HudArt.MarketEdge);
        rule.anchorMin = Vector2.zero;
        rule.anchorMax = Vector2.right;
        rule.offsetMin = Vector2.zero;
        rule.offsetMax = new Vector2(0, 1);

        phaseBadge = Play2HudArt.Plate("Table Phase", potPanel, new Vector2(-130, 0), new Vector2(95, 26), "MarketMoss");
        phase = Play2UGui.Text("Phase", phaseBadge, "", Vector2.zero, new Vector2(88, 25), 15,
            Play2HudArt.MarketMuted, font);
        Play2HudArt.Fit(phase, 12);

        actionTray = Play2HudArt.Plate("Market Action Tray", controls, Vector2.zero, new Vector2(326, 107), "MarketPanel");
        actionTray.SetAsFirstSibling();
        var rim = AddMarketEdge(actionTray);
        rim.effectColor = Play2UGui.Hex("455448A6");
        turnMarker = Play2UGui.Image(Play2UGui.Rect("Your Turn Marker", controls, new Vector2(-145, 27),
            new Vector2(3, 22)), VillageTurn);
        // Fold, check/call and bet/raise stay in the same positions as the amount changes.
        for (int i = 0; i < 3; i++)
        {
            var row = actionRows[i].rectTransform;
            row.anchoredPosition = new Vector2((i - 1) * 104, -18);
            row.sizeDelta = new Vector2(98, 46);
            actionLabels[i].rectTransform.sizeDelta = new Vector2(90, 40);
        }
        actionRows[3].rectTransform.anchoredPosition = new Vector2(113, 26);
        actionRows[3].rectTransform.sizeDelta = new Vector2(80, 27);
        actionLabels[3].rectTransform.sizeDelta = new Vector2(70, 24);
        actionLabels[3].fontSizeMax = 15;
        RefreshTurnControls();
    }

    internal void SetVillageTheme(bool value)
    {
        village = value;
        themeChanged = true;
        topBar.gameObject.SetActive(village);
        phaseBadge.gameObject.SetActive(village);
        potShadow.enabled = !village;
        potPanel.anchorMin = potPanel.anchorMax = village ? new Vector2(.5f, 1f) : Vector2.up;
        potPanel.sizeDelta = new Vector2(village ? 443 : 216, 52);
        potPanel.GetComponent<Image>().color = village ? Color.clear : Play2UGui.Hex("142023E8");
        StyleText(potAndAnte, village ? new Vector2(154, 36) : new Vector2(194, 30),
            TextAlignmentOptions.MidlineLeft, village ? Play2HudArt.MarketInk : Play2UGui.Gold);
        potAndAnte.textWrappingMode = village ? TextWrappingModes.NoWrap : TextWrappingModes.Normal;
        potAndAnte.rectTransform.anchoredPosition = village ? new Vector2(8, 0) : new Vector2(0, 6);
        StyleText(street, village ? new Vector2(200, 25) : new Vector2(194, 18),
            TextAlignmentOptions.MidlineLeft, village ? Play2HudArt.MarketMuted : Play2UGui.Cream);
        street.rectTransform.anchoredPosition = village ? new Vector2(169, 0) : new Vector2(0, -13);
        StyleHeaderButton((RectTransform)leaveButton.transform);
        StyleHeaderButton((RectTransform)settingsButton.transform);
        StyleHeaderButton(handGuide.HelpButton);
        ((RectTransform)feedback.transform.parent).anchoredPosition = new Vector2(0, village ? -80 : -32);
        ((RectTransform)notice.transform.parent).anchoredPosition = new Vector2(0, village ? -129 : -85);

        Play2HudArt.Apply(actionTray.GetComponent<Image>(), village ? "MarketPanel" : "PlayingPanel");
        actionTray.GetComponent<Outline>().enabled = village;
        turnMarker.color = village ? VillageTurn : Play2UGui.Gold;
        ownTurn.GetComponentInChildren<TMP_Text>(true).color = village ? Play2HudArt.MarketAccent : Play2UGui.Gold;

        StylePicker(sizing);
        StylePicker(accusation);
        Play2HudArt.Apply(showdownCaption.GetComponent<Image>(), village ? "MarketSeat" : "PlayingBadge");
        showdownTitle.color = village ? Play2HudArt.MarketAccent : Play2UGui.Gold;
        showdownDetail.color = village ? Play2HudArt.MarketInk : Play2UGui.Cream;
        handGuide.SetVillageTheme(village);
        settlementCard.SetVillageTheme(village);
        AlignVillageChrome();
    }

    private void RefreshTurnControls()
    {
        controls.gameObject.SetActive(acting);
        actionRows[3].gameObject.SetActive(acting && actionOpacity[3].interactable);
    }

    private void AlignVillageChrome()
    {
        var leave = (RectTransform)leaveButton.transform;
        if (!village)
        {
            leave.anchoredPosition = new Vector2(60, -32);
            potPanel.anchoredPosition = new Vector2(222, -35);
            return;
        }

        float leftDock = ((RectTransform)root.parent).rect.width - root.rect.width;
        topBar.offsetMin = new Vector2(-leftDock, -VillageBarHeight);
        topBar.offsetMax = Vector2.zero;
        leave.anchoredPosition = new Vector2(60 - leftDock, -VillageBarHeight / 2);
        potPanel.anchoredPosition = new Vector2(-leftDock / 2f, -VillageBarHeight / 2);
    }

    private void StyleHeaderButton(RectTransform button)
    {
        Play2HudArt.Apply(button.GetComponent<Image>(), village ? "MarketButton" : "PlayingBadge");
        var position = button.anchoredPosition;
        if (button != (RectTransform)leaveButton.transform)
            button.anchoredPosition = new Vector2(position.x, village ? -VillageBarHeight / 2 : -32);
        button.GetComponentInChildren<TMP_Text>(true).color = village ? Play2HudArt.MarketInk : Play2UGui.Cream;
    }

    private void DrawSeatTheme(int i, bool own, bool hasTurn, bool won)
    {
        var label = seatLabels[i];
        var stack = seatStacks[i];
        var state = seatStates[i];
        var portrait = seatPortraits[i];
        var wagerBack = seatWagerBacks[i];
        var fill = seatPanels[i].GetComponent<Image>();
        var outline = seatOutlines[i];
        bool withStatus = hasTurn || won || !string.IsNullOrEmpty(state.text);
        bool allIn = !own && state.text == "올인";
        bool wager = allIn || (!own && (state.text.StartsWith("베팅 ", System.StringComparison.Ordinal)
            || state.text.Contains("  |  베팅 ")));
        outline.effectDistance = hasTurn ? new Vector2(2, -2) : new Vector2(1, -1);
        state.fontStyle = hasTurn || wager ? FontStyles.Bold : FontStyles.Normal;
        state.fontSizeMax = wager ? 17 : 14;
        portrait.enabled = !own && portrait.texture != null;
        wagerBack.enabled = wager;
        Color nameColor = Play2HudArt.SeatNameColor(i + 1);
        if (!village)
        {
            seatPanels[i].sizeDelta = new Vector2(152, 56);
            StyleText(label, new Vector2(104, 20), TextAlignmentOptions.Center, nameColor);
            StyleText(stack, new Vector2(144, 24), TextAlignmentOptions.Center, Play2UGui.Cream);
            label.rectTransform.anchoredPosition = new Vector2(9, withStatus ? 16 : 12);
            portrait.rectTransform.anchoredPosition = new Vector2(-55, label.rectTransform.anchoredPosition.y);
            stack.rectTransform.anchoredPosition = new Vector2(0, own ? 5 : withStatus ? -1 : -8);
            fill.color = own ? Color.clear : won ? SeatAwarded : hasTurn ? SeatActing : SeatIdle;
            state.rectTransform.anchoredPosition = new Vector2(0, -19);
            state.color = Play2UGui.Gold;
            seatTurns[i].color = Play2UGui.Gold;
            seatTurns[i].rectTransform.anchoredPosition = new Vector2(own ? -94 : -69, 0);
            seatTurns[i].rectTransform.sizeDelta = new Vector2(3, 38);
            state.rectTransform.sizeDelta = new Vector2(136, 19);
            state.alignment = TextAlignmentOptions.Center;
            outline.effectColor = Play2UGui.Gold;
            outline.enabled = hasTurn && !own;
        }
        else
        {
            seatPanels[i].sizeDelta = new Vector2(152, withStatus ? 52 : 34);
            Play2HudArt.Apply(fill, "MarketSeat");
            if (hasTurn || won) fill.color = Play2UGui.Hex("2E382DF8");
            outline.effectColor = Play2UGui.Hex("F0C17EDF");
            StyleText(label, new Vector2(63, 20), TextAlignmentOptions.MidlineLeft, nameColor);
            StyleText(stack, new Vector2(45, 20), TextAlignmentOptions.MidlineRight, Play2HudArt.MarketMuted);
            float nameRowY = withStatus ? 12 : 0;
            label.rectTransform.anchoredPosition = new Vector2(-8, nameRowY);
            stack.rectTransform.anchoredPosition = new Vector2(45, nameRowY);
            portrait.rectTransform.anchoredPosition = new Vector2(-54, nameRowY);
            StyleText(state, new Vector2(128, 19), TextAlignmentOptions.MidlineLeft,
                hasTurn || won ? Play2HudArt.MarketAccent : Play2HudArt.MarketMuted);
            state.rectTransform.anchoredPosition = new Vector2(0, -12);
            seatTurns[i].color = VillageTurn;
            seatTurns[i].rectTransform.anchoredPosition = new Vector2(-70, 0);
            seatTurns[i].rectTransform.sizeDelta = new Vector2(hasTurn ? 3 : 2, 25);
            outline.enabled = hasTurn && !own;
        }

        if (!wager) return;
        float badgeWidth = allIn ? 47 : hasTurn ? 128 : 83;
        float badgeCenter = village ? -64 + badgeWidth / 2 : 0;
        float badgeY = village ? -12 : -19;
        wagerBack.color = allIn ? AllInFill : WagerFill;
        wagerBack.rectTransform.sizeDelta = new Vector2(badgeWidth, village ? 20 : 18);
        wagerBack.rectTransform.anchoredPosition = new Vector2(badgeCenter, badgeY);
        StyleText(state, new Vector2(badgeWidth - 8, 19), TextAlignmentOptions.Center, allIn ? AllInInk : WagerInk);
        state.rectTransform.anchoredPosition = new Vector2(badgeCenter, badgeY);
    }

    private void DrawActionTheme(int index, bool enabled)
    {
        if (village)
        {
            Play2HudArt.Apply(actionRows[index], enabled && index == 1
                ? "MarketPrimary" : "MarketButton");
            if (!enabled) actionRows[index].color = Play2UGui.Hex("29352D");
            actionLabels[index].color = !enabled ? Play2HudArt.MarketMuted
                : index == 1 ? Play2HudArt.MarketActionInk : Play2HudArt.MarketInk;
            return;
        }

        Play2HudArt.Apply(actionRows[index], enabled && index == 1 ? "GoldButton" : "PlayingAction");
        if (!enabled) actionRows[index].color = Play2UGui.Hex("1A282BFF");
        actionLabels[index].color = !enabled ? Play2UGui.Hex("8FA19FFF") : index == 1 ? PaperInk : Play2UGui.Cream;
    }

    private static Outline AddMarketEdge(RectTransform target)
    {
        var edge = target.gameObject.AddComponent<Outline>();
        edge.effectColor = Play2HudArt.MarketEdge;
        edge.effectDistance = new Vector2(1, -1);
        edge.enabled = false;
        return edge;
    }

    private static void StyleText(TMP_Text text, Vector2 size, TextAlignmentOptions alignment, Color color)
    {
        text.rectTransform.sizeDelta = size;
        text.alignment = alignment;
        text.color = color;
    }

    private void StylePicker(RectTransform picker)
    {
        var body = picker.Find(picker == sizing ? "Bet Card" : "Accusation Card");
        Play2HudArt.Apply(body.GetComponent<Image>(), village ? "MarketPanel" : "PinePanel");
        foreach (var button in body.GetComponentsInChildren<Button>(true))
        {
            if (button.name.StartsWith("Target ") || button.name == "Previous" || button.name == "Next") continue;
            if (button.name == "Confirm Accusation" || button.name == "취소")
            {
                button.GetComponentInChildren<TMP_Text>(true).color = Play2UGui.Hex("FFF4D5");
                continue;
            }
            Play2HudArt.Apply((Image)button.targetGraphic, button.name == "Commit"
                ? village ? "MarketPrimary" : "GoldButton"
                : village ? "MarketButton" : button.name == "Cancel Bet" ? "HeaderBadge" : "ActionRow");
            button.GetComponentInChildren<TMP_Text>(true).color = button.name == "Commit" ? PaperInk
                : village ? Play2HudArt.MarketInk : Play2UGui.Cream;
        }

        foreach (var label in body.GetComponentsInChildren<TMP_Text>(true))
        {
            if (label.GetComponentInParent<Button>() != null) continue;
            label.color = village ? Play2HudArt.MarketInk
                : label == betHeading ? Play2UGui.Gold : Play2UGui.Cream;
        }
        if (suspects.Length > 0) UpdateSuspect();
    }

    private static string PhaseName(int value) => ((HoldemStreet)value) switch
    {
        HoldemStreet.Preflop => "프리플랍",
        HoldemStreet.Flop => "플랍",
        HoldemStreet.Turn => "턴",
        HoldemStreet.River => "리버",
        _ => "정산"
    };
}
