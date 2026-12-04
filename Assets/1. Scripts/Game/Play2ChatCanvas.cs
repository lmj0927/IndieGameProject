using System.Collections.Generic;
using System.Linq;
using TMPro;
using Poker.Application;
using Poker.Foundation;
using Poker.Transport;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public sealed class Play2ChatCanvas : MonoBehaviour
{
    [SerializeField] private GameObject panel;
    [SerializeField] private UnityEngine.UI.ScrollRect scroll;
    [SerializeField] private TMPro.TMP_Text messages;
    [SerializeField] private TMPro.TMP_InputField input;
    [SerializeField] private UnityEngine.UI.Toggle dealer;
    [SerializeField] private UnityEngine.UI.Button send;

    internal const float DockWidth = 280f;
    private const float RowSpacing = 5f;
    private const float PhaseDividerHeight = 23f;
    private static readonly Color ChatText = Play2UGui.Hex("F0E6CB");

    private Play2TablePreview table;
    private HoldemRoomPacket packet;
    private RectTransform panelRect, scrollRect, scrollbarRail, marketHeader;
    private RectTransform chatUnderline;
    private VerticalLayoutGroup chatLayout;
    private bool village;
    private Graphic originalPanel;
    private RectTransform marketDock, marketPanel, composer;
    private Image composerSurface;
    private Image inputBackground;
    private Button chatTab;
    private readonly List<MessageRow> rows = new();
    private sealed class MessageRow
    {
        internal RectTransform Root, MessageLine;
        internal HorizontalLayoutGroup Line;
        internal TMP_Text Speaker, Text, Phase;
        internal Image LeftRule, RightRule;
        internal LayoutElement BodySize, BubbleSize;
        internal Image Bubble;
        internal RawImage Portrait;
        internal bool ShowIdentity;
        internal int Seat;
    }
    private UnityEngine.UI.Outline inputFocus;
    private GameObject closeHint;
    private long firstMessage = -1, lastMessage = -1;
    private (long hand, int street) lastPhase;
    private bool composing, recordsOpen, focusRequested;
    private int requestedEditFrame = -1;
    private int releasedFocusFrame = -1;
    private InputAction openChat;
    private TMP_Text historyLabel, chatHeading, unreadLabel;
    private UnityEngine.UI.Button unreadButton;
    private long readThrough;
    private int shownUnread;
    private TMP_Text requestHint, sendLabel, dealerLabel;
    private UnityEngine.UI.Image dealerBackground;
    private Play2RoomSession roomSession;
    private string pendingId, pendingText;
    private bool canRequest, requestExpiredOnSend;
    private float pendingSince;
    private bool deliveryUnconfirmed;
    private float dealerReceiptUntil;
    private string dealerFeedback, requestHand, requestText;
    private int requestBoardCount;
    private string practiceGraceWindow;
    private float practiceGraceUntil;
    private float savedChatOffset;
    private int visibleRecords = -1;
    private readonly List<(int street, int accuser, int target, bool caught)> verdicts = new();
    internal TMPro.TMP_FontAsset Font => messages.font;
    internal bool IsTyping => panel.activeInHierarchy && pendingId == null
        && (input.isFocused || requestedEditFrame == Time.frameCount);

    internal bool WaitingForSpectatorRequest()
    {
        if (!dealer.isOn || !canRequest || packet?.ownUtterances?.windowId == null) return false;
        var self = System.Array.Find(packet.game.seats, seat => seat.viewer);
        if (self == null || (self.status != (int)HoldemSeatStatus.Folded && self.status != (int)HoldemSeatStatus.Busted))
            return false;
        string window = packet.ownUtterances.windowId;
        if (practiceGraceWindow != window)
        {
            practiceGraceWindow = window;
            practiceGraceUntil = Time.unscaledTime + 5f;
        }
        return Time.unscaledTime < practiceGraceUntil;
    }

    internal void Initialize(Play2TablePreview owner)
    {
        table = owner;
        roomSession = Play2RoomSession.Current;
        roomSession.ChatReceived += ReceiveChat;
        BuildLayout();
        input.SetTextWithoutNotify(roomSession.ChatDraft);
        dealer.SetIsOnWithoutNotify(roomSession.ChatDraftToDealer);
        deliveryUnconfirmed = roomSession.ChatDeliveryUnconfirmed;
        roomSession.ClearChatDraft();
        input.richText = input.textComponent.richText = false;
        if (input.placeholder is TMP_Text hint) hint.text = "Enter로 대화하기";
        openChat = new InputAction("Open table chat", InputActionType.Button);
        openChat.AddBinding("<Keyboard>/enter");
        openChat.AddBinding("<Keyboard>/numpadEnter");
        openChat.performed += _ => focusRequested = panel.activeInHierarchy && input.interactable
            && pendingId == null && !input.isFocused;
        openChat.Enable();
        send.onClick.AddListener(() => Send(fromKeyboard: false));
        input.onSelect.AddListener(_ =>
        {
            requestedEditFrame = Time.frameCount;
        });
        input.onDeselect.AddListener(_ =>
        {
            releasedFocusFrame = Time.frameCount;
            requestedEditFrame = -1;
        });
        input.onSubmit.AddListener(_ =>
        {
            focusRequested = true;
            Send(fromKeyboard: true);
        });
        dealer.onValueChanged.AddListener(_ =>
        {
            RefreshComposer();
            if (recordsOpen || pendingId != null) return;
            input.selectionStringAnchorPosition = input.selectionStringFocusPosition = input.text.Length;
            focusRequested = true;
        });
        input.onValueChanged.AddListener(_ =>
        {
            deliveryUnconfirmed = false;
            RefreshComposer();
        });
        input.onFocusSelectAll = false;
        input.resetOnDeActivation = false;
        input.restoreOriginalTextOnEscape = false;
        panel.SetActive(false);
    }

    private void BuildLayout()
    {
        messages.font = Play2HudArt.TableFont(messages.font);
        input.fontAsset = Font;
        panelRect = (RectTransform)panel.transform;
        panelRect.pivot = Vector2.zero;
        originalPanel = panel.GetComponent<Graphic>();
        originalPanel.color = Play2UGui.Hex("152420");
        marketDock = Play2UGui.Panel("Market Chat Dock", panelRect.parent, Vector2.zero, Vector2.zero,
            Play2UGui.Hex("171E1A"));
        marketDock.SetAsFirstSibling();
        marketDock.anchorMin = Vector2.zero;
        marketDock.anchorMax = Vector2.up;
        marketDock.offsetMin = Vector2.zero;
        marketDock.offsetMax = new Vector2(DockWidth, -Play2TableHud.VillageBarHeight);
        marketDock.gameObject.SetActive(false);
        marketPanel = Play2UGui.Fill("Market Chat Surface", panelRect);
        Play2UGui.Image(marketPanel, Play2UGui.Hex("1C2420"), true);

        scrollRect = (RectTransform)scroll.transform;
        scroll.movementType = UnityEngine.UI.ScrollRect.MovementType.Clamped;
        messages.enabled = false;
        chatLayout = scroll.content.gameObject.AddComponent<VerticalLayoutGroup>();
        chatLayout.childAlignment = TextAnchor.UpperLeft;
        chatLayout.childControlWidth = chatLayout.childControlHeight = true;
        chatLayout.childForceExpandWidth = true;
        chatLayout.childForceExpandHeight = false;
        chatLayout.spacing = RowSpacing;

        marketHeader = Play2HudArt.Plate("Market Chat Header", panelRect, Vector2.zero, Vector2.zero, "MarketMoss");
        marketHeader.SetAsFirstSibling();
        marketPanel.SetAsFirstSibling();
        marketHeader.anchorMin = Vector2.up;
        marketHeader.anchorMax = Vector2.one;
        marketHeader.offsetMin = new Vector2(0, -36);
        marketHeader.offsetMax = Vector2.zero;

        chatTab = Play2HudArt.Button("Chat Tab", panelRect, "", Vector2.zero, new Vector2(56, 31),
            "MarketButton", ChatText, Font, () => { if (recordsOpen) ToggleHistory(); });
        chatTab.targetGraphic.color = Color.clear;
        var tabRect = (RectTransform)chatTab.transform;
        tabRect.anchorMin = tabRect.anchorMax = tabRect.pivot = Vector2.up;
        tabRect.anchoredPosition = new Vector2(3, -3);
        var label = Play2UGui.Text("Chat Heading", panelRect, "대화", new Vector2(21, -4), new Vector2(61, 30),
            16, ChatText, Font, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        label.rectTransform.anchorMin = label.rectTransform.anchorMax = label.rectTransform.pivot = Vector2.up;
        label.rectTransform.anchoredPosition = new Vector2(21, -4);
        chatHeading = label;
        unreadButton = Play2HudArt.Button("New Chat Messages", panelRect, "", Vector2.zero, new Vector2(115, 27),
            "ActionRow", Play2UGui.Gold, Font, ShowLatestMessages, 15);
        var unreadRect = (RectTransform)unreadButton.transform;
        unreadRect.anchorMin = unreadRect.anchorMax = unreadRect.pivot = Vector2.up;
        unreadRect.anchoredPosition = new Vector2(9, -5);
        unreadButton.targetGraphic.color = Play2UGui.PineInset;
        unreadLabel = unreadButton.GetComponentInChildren<TMP_Text>();
        unreadButton.gameObject.SetActive(false);
        var hint = Play2UGui.Text("Chat Close Hint", panelRect, "Esc 입력 종료", new Vector2(-57, -23), new Vector2(100, 20),
            13, Play2UGui.Gold, Font, TextAlignmentOptions.MidlineRight);
        hint.rectTransform.anchorMin = hint.rectTransform.anchorMax = Vector2.one;
        closeHint = hint.gameObject;
        var history = Play2HudArt.Button("History", panelRect, "판 기록", Vector2.zero, new Vector2(90, 27),
            "ActionRow", Play2UGui.Cream, Font, ToggleHistory, 14);
        history.targetGraphic.color = Color.clear;
        var header = (RectTransform)history.transform;
        header.anchorMin = header.anchorMax = new Vector2(.5f, 1);
        header.anchoredPosition = new Vector2(0, -19);
        historyLabel = history.GetComponentInChildren<TMP_Text>();
        chatUnderline = Play2UGui.Panel("Chat Tab Marker", panelRect, Vector2.zero, new Vector2(28, 3),
            Play2UGui.Hex("F5B96C"));
        chatUnderline.anchorMin = chatUnderline.anchorMax = Vector2.up;
        var divider = Play2UGui.Panel("Chat Divider", panelRect, Vector2.zero, Vector2.zero,
            Play2UGui.Hex("C1CEC22B"));
        divider.anchorMin = Vector2.up;
        divider.anchorMax = Vector2.one;
        divider.offsetMin = new Vector2(10, -36);
        divider.offsetMax = new Vector2(-10, -35);

        scrollbarRail = Play2UGui.Panel("Scrollbar Rail", scrollRect, Vector2.zero, Vector2.zero, Play2UGui.PineInset);
        scrollbarRail.anchorMin = Vector2.right;
        scrollbarRail.anchorMax = Vector2.one;
        scrollbarRail.offsetMin = new Vector2(8, 0);
        scrollbarRail.offsetMax = new Vector2(11, 0);
        var track = Play2UGui.Fill("Scrollbar", scrollbarRail);
        Play2UGui.Image(track, Color.clear, true);
        var thumb = Play2UGui.Fill("Thumb", track);
        var thumbImage = Play2UGui.Image(thumb, Play2UGui.Hex("B7C9C58F"));
        var bar = track.gameObject.AddComponent<UnityEngine.UI.Scrollbar>();
        bar.direction = UnityEngine.UI.Scrollbar.Direction.BottomToTop;
        bar.handleRect = thumb;
        bar.targetGraphic = thumbImage;
        bar.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
        scroll.verticalScrollbar = bar;
        scroll.verticalScrollbarVisibility = UnityEngine.UI.ScrollRect.ScrollbarVisibility.AutoHide;

        composer = Play2HudArt.Plate("Chat Composer", panelRect, Vector2.zero, Vector2.zero, "MarketMoss");
        composer.anchorMin = Vector2.zero;
        composer.anchorMax = Vector2.right;
        composer.offsetMin = new Vector2(0, 0);
        composer.offsetMax = new Vector2(0, 92);
        composerSurface = composer.GetComponent<Image>();
        var composerEdge = Play2UGui.Panel("Composer Edge", composer, Vector2.zero, Vector2.zero, Play2HudArt.MarketEdge);
        composerEdge.anchorMin = Vector2.up;
        composerEdge.anchorMax = Vector2.one;
        composerEdge.offsetMin = new Vector2(12, -1);
        composerEdge.offsetMax = new Vector2(-12, 0);

        var inputRect = (RectTransform)input.transform;
        inputRect.SetParent(composer, false);
        inputRect.anchorMin = Vector2.zero;
        inputRect.anchorMax = Vector2.right;
        inputRect.offsetMin = new Vector2(12, 12);
        inputRect.offsetMax = new Vector2(-88, 53);
        if (input.targetGraphic != null)
            input.targetGraphic = inputBackground = Play2HudArt.Skin(input.targetGraphic, "PlayingInput");
        input.textComponent.color = ChatText;
        input.textComponent.fontSize = 17;
        if (input.placeholder is TMP_Text placeholder)
        {
            placeholder.color = Play2UGui.Hex("ABAFA1");
            placeholder.fontStyle = FontStyles.Normal;
            placeholder.fontSize = 16;
        }
        inputFocus = inputRect.gameObject.AddComponent<UnityEngine.UI.Outline>();
        inputFocus.effectColor = Play2UGui.Gold;
        inputFocus.effectDistance = new Vector2(1, 1);
        var dealerRect = (RectTransform)dealer.transform;
        dealerRect.SetParent(composer, false);
        dealerRect.anchorMin = dealerRect.anchorMax = dealerRect.pivot = Vector2.zero;
        dealerRect.anchoredPosition = new Vector2(12, 56);
        dealerRect.sizeDelta = new Vector2(104, 25);
        foreach (Transform child in dealerRect) child.gameObject.SetActive(false);
        dealer.graphic = null;
        dealer.transition = UnityEngine.UI.Selectable.Transition.None;
        dealer.navigation = new Navigation { mode = Navigation.Mode.None };
        dealerBackground = Play2UGui.Image(Play2UGui.Fill("Request Mode", dealerRect), Play2UGui.PineInset, true);
        dealer.targetGraphic = dealerBackground;
        dealerLabel = Play2UGui.Text("Request Label", dealerRect, "딜러 요청", Vector2.zero, new Vector2(100, 24),
            14, ChatText, Font, style: FontStyles.Bold);
        requestHint = Play2UGui.Text("Request Hint", composer, "", Vector2.zero, Vector2.zero,
            13, ChatText, Font, TextAlignmentOptions.MidlineLeft);
        requestHint.textWrappingMode = TextWrappingModes.NoWrap;
        requestHint.overflowMode = TextOverflowModes.Ellipsis;
        var hintRect = requestHint.rectTransform;
        hintRect.anchorMin = Vector2.zero;
        hintRect.anchorMax = Vector2.right;
        hintRect.offsetMin = new Vector2(124, 56);
        hintRect.offsetMax = new Vector2(-12, 81);
        var sendRect = (RectTransform)send.transform;
        sendRect.SetParent(composer, false);
        sendRect.anchorMin = sendRect.anchorMax = sendRect.pivot = Vector2.right;
        sendRect.anchoredPosition = new Vector2(-12, 12f);
        sendRect.sizeDelta = new Vector2(68, 41);
        send.targetGraphic = Play2HudArt.Skin(send.targetGraphic, "PlayingSend");
        send.targetGraphic.raycastTarget = true;
        sendLabel = send.GetComponentInChildren<TMP_Text>();
        sendLabel.font = Font;
        sendLabel.color = ChatText;
        sendLabel.fontSize = 16;
        // Keep the action readable even while the empty composer cannot send.
        var colors = send.colors;
        colors.disabledColor = new Color(.74f, .75f, .70f, 1f);
        send.colors = colors;
        sendLabel.enableAutoSizing = false;
        var caption = sendLabel.rectTransform;
        caption.anchorMin = Vector2.zero; caption.anchorMax = Vector2.one;
        caption.offsetMin = Vector2.zero; caption.offsetMax = Vector2.zero;
        sendLabel.alignment = TextAlignmentOptions.Center;
        send.transform.SetAsLastSibling();
        ApplyLayout();
    }

    internal bool HandleEnter()
    {
        if (!focusRequested) return false;
        focusRequested = false;
        if (!panel.activeInHierarchy || !input.interactable || pendingId != null) return false;
        if (recordsOpen) ToggleHistory();
        input.Select();
        input.ActivateInputField();
        requestedEditFrame = Time.frameCount;
        return true;
    }

    internal void DiscardFocusRequest() => focusRequested = false;
    private void OnDestroy()
    {
        PreserveReconnectDraft();
        openChat?.Dispose();
        if (roomSession != null) roomSession.ChatReceived -= ReceiveChat;
    }

    private void PreserveReconnectDraft()
    {
        if (roomSession == null || !roomSession.CanReconnect || packet?.hasGame != true) return;
        roomSession.ChatDraft = input.text;
        roomSession.ChatDraftToDealer = dealer.isOn;
        roomSession.ChatDeliveryUnconfirmed = pendingId != null || deliveryUnconfirmed;
    }

    private void ToggleHistory()
    {
        if (packet?.hasGame != true) return;
        if (!recordsOpen) savedChatOffset = scroll.verticalNormalizedPosition <= .02f ? -1 : scroll.content.anchoredPosition.y;
        recordsOpen = !recordsOpen;
        if (recordsOpen)
        {
            focusRequested = false;
            input.DeactivateInputField();
            requestedEditFrame = -1;
        }
        firstMessage = lastMessage = -2;
        visibleRecords = -1;
        RefreshRows(true);
        if (!recordsOpen) RestoreScroll(savedChatOffset >= 0, savedChatOffset);
    }

    private void ShowLatestMessages()
    {
        if (recordsOpen) ToggleHistory();
        RestoreScroll(false, 0);
        UpdateUnread();
    }

    private void UpdateUnread()
    {
        var entries = packet?.chat?.entries;
        if (entries == null || !panel.activeInHierarchy) return;
        long latest = entries.Length == 0 ? 0 : entries[entries.Length - 1].sequence;
        if (!recordsOpen && (scroll.content.rect.height <= scroll.viewport.rect.height
            || scroll.verticalNormalizedPosition <= .01f))
            readThrough = latest;
        int unread = (int)System.Math.Clamp(latest - readThrough, 0L, entries.LongLength);
        if (unread == shownUnread) return;
        shownUnread = unread;
        if (unread > 0) unreadLabel.text = $"새 대화 {unread} ↓";
        StyleTabs();
    }

    private void LateUpdate()
    {
        UpdateUnread();
        if (composing != IsTyping) SetComposing(IsTyping);
        UpdateRequestResult();
        if (pendingId != null && Time.unscaledTime - pendingSince >= 10f)
        {
            pendingId = pendingText = null;
            deliveryUnconfirmed = true;
            RefreshComposer();
        }
        if (dealerReceiptUntil > 0 && Time.unscaledTime >= dealerReceiptUntil)
        {
            dealerReceiptUntil = 0;
            RefreshComposer();
        }
    }

    private void UpdateRequestResult()
    {
        if (requestHand == null || packet?.hasGame != true || table.IsDealing) return;
        var game = packet.game;
        if (requestHand == game.handId && game.board.Length <= requestBoardCount && !game.hasResult) return;
        if (requestHand == game.handId && game.board.Length > requestBoardCount)
        {
            bool changed = packet.dealerSelections?.Any(selection => selection.handId == requestHand
                && selection.speaker == packet.viewerSeat && selection.text == requestText
                && selection.cardChanged && selection.boardIndex >= requestBoardCount) == true;
            ShowDealerFeedback(changed ? "내 요청 채택" : "이번 공개는 변경 없음");
        }
        requestHand = requestText = null;
    }

    private void ShowDealerFeedback(string feedback)
    {
        dealerFeedback = feedback;
        dealerReceiptUntil = Time.unscaledTime + 4f;
        RefreshComposer();
    }

    internal bool CaptureTableInput()
    {
        // TMP can finish editing before the table processes the same Escape or click.
        if (!panel.activeInHierarchy || (!recordsOpen && !IsTyping && !composing && releasedFocusFrame != Time.frameCount)) return false;
        var keyboard = Keyboard.current;
        var mouse = Mouse.current;
        bool clickedOutside = mouse != null && mouse.leftButton.wasPressedThisFrame
            && !RectTransformUtility.RectangleContainsScreenPoint(panelRect, mouse.position.ReadValue());
        if (keyboard?.escapeKey.wasPressedThisFrame == true || clickedOutside)
        {
            focusRequested = false;
            var events = EventSystem.current;
            if (events != null && events.currentSelectedGameObject != null
                && events.currentSelectedGameObject.transform.IsChildOf(panelRect))
                events.SetSelectedGameObject(null);
            input.DeactivateInputField();
            if (recordsOpen) ToggleHistory();
            requestedEditFrame = -1;
        }
        return true;
    }

    internal void SetVillageTheme(bool value)
    {
        village = value;
        bool keepOffset = scroll.verticalNormalizedPosition > .01f;
        float offset = scroll.content.anchoredPosition.y;
        originalPanel.enabled = !village;
        marketPanel.gameObject.SetActive(village);
        marketDock.gameObject.SetActive(village && panel.activeSelf);
        marketHeader.gameObject.SetActive(village);
        chatLayout.spacing = RowSpacing;
        sendLabel.color = village ? Play2HudArt.MarketInk : ChatText;
        unreadLabel.color = village ? Play2HudArt.MarketInk : Play2UGui.Gold;
        Play2HudArt.Apply(composerSurface, village ? "MarketMoss" : "PinePanel");
        unreadButton.targetGraphic.color = village ? Play2UGui.Hex("36433A") : Play2UGui.PineInset;
        var history = (RectTransform)historyLabel.transform.parent;
        history.anchorMin = history.anchorMax = new Vector2(village ? 0 : .5f, 1);
        history.anchoredPosition = new Vector2(village ? 95 : 0, -19);
        chatHeading.rectTransform.anchoredPosition = new Vector2(village ? 13 : 21, -4);
        var unreadRect = (RectTransform)unreadButton.transform;
        unreadRect.anchorMin = unreadRect.anchorMax = unreadRect.pivot = village ? Vector2.one : Vector2.up;
        unreadRect.anchoredPosition = new Vector2(village ? -8 : 9, -5);
        StyleTabs();
        input.textComponent.color = village ? Play2HudArt.MarketInk : ChatText;
        if (input.placeholder is TMP_Text placeholder)
            placeholder.color = village ? Play2HudArt.MarketMuted : Play2UGui.Hex("ABAFA1");
        inputFocus.effectColor = dealer.isOn ? Play2UGui.Hex("F5B96C")
            : village ? Play2HudArt.MarketEdge : Play2UGui.Gold;
        var colors = send.colors;
        colors.disabledColor = village ? Color.white : new Color(.74f, .75f, .70f, 1f);
        send.colors = colors;
        foreach (var row in rows) PaintRow(row);
        ApplyLayout();
        RefreshComposer();
        if (panel.activeInHierarchy) RestoreScroll(keepOffset, offset);
    }

    private void SetComposing(bool value)
    {
        composing = value;
        closeHint.SetActive(value);
        inputFocus.enabled = value;
        if (inputBackground != null)
            inputBackground.color = village
                ? value ? Play2UGui.Hex("19221C") : Play2UGui.Hex("121915")
                : value ? Play2UGui.Hex("24383B") : Play2UGui.Hex("0E191C");
        StyleTabs();
    }

    private void StyleTabs()
    {
        chatTab.gameObject.SetActive(village);
        chatHeading.gameObject.SetActive(village || shownUnread == 0);
        unreadButton.gameObject.SetActive(shownUnread > 0 && (!village || !composing));
        chatUnderline.gameObject.SetActive(village);
        chatUnderline.anchoredPosition = new Vector2(recordsOpen ? 95 : 27, -35);
        chatHeading.color = village ? recordsOpen ? Play2HudArt.MarketMuted : Play2HudArt.MarketInk : ChatText;
        historyLabel.color = village ? recordsOpen ? Play2HudArt.MarketInk : Play2HudArt.MarketMuted : ChatText;
    }

    private void ApplyLayout()
    {
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.up;
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = new Vector2(DockWidth, village ? -Play2TableHud.VillageBarHeight : 0);
        scrollRect.offsetMin = new Vector2(12, 99);
        scrollRect.offsetMax = new Vector2(village ? -17 : -23, -44);
        SetComposing(composing);
        scrollbarRail.gameObject.SetActive(true);
    }

    private void RestoreScroll(bool keepOffset, float offset)
    {
        UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
        scroll.StopMovement();
        float maxOffset = scroll.content.rect.height - scroll.viewport.rect.height;
        scroll.verticalNormalizedPosition = keepOffset && maxOffset > 0 ? 1f - Mathf.Clamp01(offset / maxOffset) : 0f;
    }

    internal void Present(HoldemRoomPacket value)
    {
        if (ReferenceEquals(packet, value)) return;
        if (value?.hasGame != true) PreserveReconnectDraft();
        if (packet?.sessionId != value?.sessionId || packet?.viewerSeat != value?.viewerSeat)
            readThrough = value?.chat?.entries?.LastOrDefault()?.sequence ?? 0;
        if (packet?.sessionId != value?.sessionId || packet?.viewerSeat != value?.viewerSeat
            || packet?.game?.handId != value?.game?.handId)
        {
            verdicts.Clear();
            visibleRecords = -1;
            firstMessage = lastMessage = -2;
        }
        packet = value;
        bool visible = packet?.hasGame == true && packet.hasChat;
        panel.SetActive(visible);
        marketDock.gameObject.SetActive(village && visible);
        if (!visible)
        {
            firstMessage = lastMessage = -1;
            recordsOpen = focusRequested = false;
            shownUnread = 0;
            pendingId = pendingText = null;
            dealerReceiptUntil = 0;
            requestHand = requestText = null;
            visibleRecords = -1;
            foreach (var row in rows) row.Root.gameObject.SetActive(false);
            input.SetTextWithoutNotify("");
            dealer.SetIsOnWithoutNotify(false);
            SetComposing(false);
            return;
        }

        canRequest = !packet.game.hasResult && !packet.paused && packet.hasOwnUtterances && packet.ownUtterances.canSubmit
            && (packet.ownUtterances.unlimitedMessages || packet.ownUtterances.remaining > 0)
            && packet.game.street < (int)HoldemStreet.River;
        input.characterLimit = packet.chat.maximumTextLength;
        RefreshComposer();

        if (packet.game.accusationOutcomes != null)
            foreach (var outcome in packet.game.accusationOutcomes)
                RememberVerdict(outcome.street, outcome.accuser, outcome.target, outcome.hit);
        var verdict = packet.hasTurnAccusation ? packet.turnAccusation : null;
        if (verdict != null && verdict.handId == packet.game.handId)
            RememberVerdict(verdict.street, verdict.accuser, verdict.target, verdict.caught);
        RefreshRows(false);
    }

    private void RememberVerdict(int street, int accuser, int target, bool caught)
    {
        var verdict = (street, accuser, caught ? target : 0, caught);
        if (!verdicts.Contains(verdict)) verdicts.Add(verdict);
    }

    private void RefreshRows(bool switching)
    {
        var records = packet.dealerSelections;
        int count = (records?.Length ?? 0) + verdicts.Count;
        historyLabel.text = recordsOpen && !village ? "대화로" : count > 0 ? $"판 기록 {count}" : "판 기록";
        StyleTabs();
        if (recordsOpen)
        {
            if (visibleRecords == count && !switching) return;
            visibleRecords = count;
            var allowed = HoldemDealerSelectionPacketReader.Read(packet);
            for (int i = 0; i < allowed.Count; i++)
            {
                var item = allowed[i];
                string card = item.AppliedCard.HasValue ? $"공용 {item.BoardIndex.Value + 1}번  {Play2HandGuide.CardText(item.AppliedCard.Value)}" : "문장 채택";
                string meaning = string.IsNullOrWhiteSpace(item.Interpretation) ? "" : "\n" + item.Interpretation;
                SetRow(i, Name(item.Speaker.Value), item.Text + meaning + "\n" + card, item.Speaker.Value);
            }
            for (int i = 0; i < verdicts.Count; i++)
            {
                var verdict = verdicts[i];
                string outcome = Play2SettlementSummary.AccusationLine(Name, verdict.accuser, verdict.target, verdict.caught);
                SetRow(allowed.Count + i, "고발", outcome);
            }
            if (count == 0) SetRow(0, "딜러", "아직 채택된 문장이나 고발이 없어요.");
            for (int i = Mathf.Max(1, count); i < rows.Count; i++) rows[i].Root.gameObject.SetActive(false);
            RestoreScroll(false, 0);
            scroll.verticalNormalizedPosition = 1;
            return;
        }
        var entries = packet.chat.entries;
        long oldest = entries.Length == 0 ? -1 : entries[0].sequence;
        long newest = entries.Length == 0 ? -1 : entries[entries.Length - 1].sequence;
        var phase = (hand: packet.game.handNumber, street: packet.game.street);
        if (oldest == firstMessage && newest == lastMessage && phase == lastPhase) return;
        bool keepScroll = scroll.content.rect.height > scroll.viewport.rect.height
            && scroll.verticalNormalizedPosition > .01f;
        float offset = scroll.content.anchoredPosition.y;
        if (keepScroll && firstMessage >= 0 && oldest > firstMessage)
        {
            int removed = (int)System.Math.Min(HoldemRoom.RetainedChatEntries, oldest - firstMessage);
            removed = Mathf.Min(rows.Count, removed);
            for (int i = 0; i < removed; i++) offset -= rows[i].Root.rect.height + RowSpacing;
            if (removed < rows.Count && !rows[removed].Phase.transform.parent.gameObject.activeSelf
                && PhaseLabel(entries[0].handNumber, entries[0].street) != null)
                offset += PhaseDividerHeight;
            offset = Mathf.Max(0, offset);
        }
        firstMessage = oldest;
        lastMessage = newest;
        lastPhase = phase;
        (long hand, int street) previous = default;
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            var section = (entry.handNumber, entry.street);
            string divider = section != previous ? PhaseLabel(entry.handNumber, entry.street) : null;
            SetRow(i, Name(entry.seat), Play2TableReactions.Describe(entry.text, packet), entry.seat, divider);
            previous = section;
        }
        int countWithDivider = entries.Length;
        if (phase != previous && !packet.game.hasResult && PhaseLabel(phase.hand, phase.street) is string active)
        {
            SetRow(countWithDivider++, null, null, divider: active);
        }
        for (int i = countWithDivider; i < rows.Count; i++) rows[i].Root.gameObject.SetActive(false);
        RestoreScroll(keepScroll, offset);
    }

    private string Name(int seat) => packet.members.FirstOrDefault(m => m.seat == seat)?.name ?? $"{seat}번";

    private static string PhaseLabel(long hand, int street)
    {
        if (hand <= 0) return null;
        return (HoldemStreet)street switch
        {
            HoldemStreet.Preflop => "프리플랍",
            HoldemStreet.Flop => "플랍",
            HoldemStreet.Turn => "턴",
            HoldemStreet.River => "리버",
            HoldemStreet.Complete => "정산",
            _ => null
        };
    }

    private void SetRow(int index, string name, string text, int seat = 0, string divider = null)
    {
        if (index == rows.Count) rows.Add(CreateMessageRow());
        var row = rows[index];
        row.Seat = seat;
        row.Phase.text = divider ?? "";
        row.Phase.transform.parent.gameObject.SetActive(divider != null);
        row.MessageLine.gameObject.SetActive(text != null);
        row.ShowIdentity = divider != null || recordsOpen || seat <= 0 || index == 0 || rows[index - 1].Seat != seat;
        row.Speaker.text = seat > 0 && seat == packet?.viewerSeat ? "나" : name;
        row.Text.text = text ?? "";
        PaintRow(row);
        row.Root.gameObject.SetActive(true);
    }

    private void PaintRow(MessageRow row)
    {
        row.Phase.color = village ? Play2UGui.Hex("D4BE91") : Play2UGui.Hex("BDC5B7");
        row.LeftRule.color = row.RightRule.color = village ? Play2UGui.Hex("C1A87765") : Play2UGui.Hex("A4BAAB65");
        bool own = !recordsOpen && row.Seat > 0 && row.Seat == packet?.viewerSeat;
        row.Line.childAlignment = own ? TextAnchor.UpperRight : TextAnchor.UpperLeft;
        bool showPortrait = !recordsOpen && Play2HudArt.SetSeatPortrait(row.Portrait, row.Seat);
        row.Portrait.gameObject.SetActive(showPortrait);
        row.Portrait.enabled = showPortrait && row.ShowIdentity;
        row.Portrait.transform.SetSiblingIndex(own ? 1 : 0);
        row.Speaker.gameObject.SetActive(row.ShowIdentity);
        row.Speaker.alignment = own ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
        row.Speaker.color = Play2HudArt.SeatNameColor(row.Seat);
        row.Bubble.color = own ? Play2UGui.Hex("344C3A") : Play2UGui.Hex("2B352F");
        if (!village) row.Bubble.color = own ? Play2UGui.Hex("305246") : Play2UGui.Hex("253737");
        row.Text.color = village ? Play2HudArt.MarketInk : ChatText;

        float width = Mathf.Clamp(
            row.Text.GetPreferredValues(row.Text.text, 1000, 1000).x + 16f,
            40f, 210f);
        if (row.ShowIdentity)
            width = Mathf.Max(width, Mathf.Min(210f, row.Speaker.GetPreferredValues(row.Speaker.text).x + 4f));
        row.BodySize.minWidth = row.BodySize.preferredWidth = width;
        row.BubbleSize.minWidth = row.BubbleSize.preferredWidth = width;
        row.BubbleSize.preferredHeight = Mathf.Max(28f,
            Mathf.Ceil(row.Text.GetPreferredValues(row.Text.text, width - 16f, 10000f).y) + 10f);
    }

    private MessageRow CreateMessageRow()
    {
        var root = Play2UGui.Rect("Chat Message", scroll.content, Vector2.zero, Vector2.zero);
        var stack = root.gameObject.AddComponent<VerticalLayoutGroup>();
        stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandWidth = true;
        stack.childForceExpandHeight = false;
        var divider = Play2UGui.Rect("Chat Phase Divider", root, Vector2.zero, Vector2.zero);
        divider.gameObject.AddComponent<LayoutElement>().preferredHeight = PhaseDividerHeight;
        var phase = Play2UGui.Text("Round Phase", divider, "", Vector2.zero, new Vector2(80, 22), 14,
            ChatText, Font, style: FontStyles.Bold);
        var left = CreatePhaseRule(divider, false);
        var right = CreatePhaseRule(divider, true);
        var messageLine = Play2UGui.Rect("Chat Message Line", root, Vector2.zero, Vector2.zero);
        var line = messageLine.gameObject.AddComponent<HorizontalLayoutGroup>();
        line.childControlWidth = line.childControlHeight = true;
        line.childForceExpandWidth = line.childForceExpandHeight = false;
        line.padding = new RectOffset(4, 4, 0, 0);
        line.spacing = 7;

        var portrait = Play2UGui.Rect("Portrait", messageLine, Vector2.zero, Vector2.zero).gameObject.AddComponent<RawImage>();
        portrait.raycastTarget = false;
        var portraitSize = portrait.gameObject.AddComponent<LayoutElement>();
        portraitSize.minWidth = portraitSize.preferredWidth = 27;
        portraitSize.preferredHeight = 27;
        var body = Play2UGui.Rect("Message Body", messageLine, Vector2.zero, Vector2.zero);
        var bodySize = body.gameObject.AddComponent<LayoutElement>();
        var content = body.gameObject.AddComponent<VerticalLayoutGroup>();
        content.childControlWidth = content.childControlHeight = true;
        content.childForceExpandWidth = true;
        content.childForceExpandHeight = false;
        content.spacing = 2;

        var speaker = Play2UGui.Text("Speaker", body, "", Vector2.zero, Vector2.zero, 14,
            Play2HudArt.MarketMuted, Font, TextAlignmentOptions.TopLeft, FontStyles.Bold);
        speaker.richText = false;
        speaker.textWrappingMode = TextWrappingModes.NoWrap;
        speaker.overflowMode = TextOverflowModes.Ellipsis;
        Play2HudArt.Fit(speaker, 11);
        var speakerSize = speaker.gameObject.AddComponent<LayoutElement>();
        speakerSize.preferredHeight = 16;

        var bubble = Play2HudArt.Plate("Message Bubble", body, Vector2.zero, Vector2.zero, "MarketButton");
        var bubbleSize = bubble.gameObject.AddComponent<LayoutElement>();
        var text = Play2UGui.Text("Message", bubble, "", Vector2.zero, Vector2.zero, 16,
            ChatText, Font, TextAlignmentOptions.MidlineLeft);
        text.richText = false;
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = new Vector2(8, 4);
        text.rectTransform.offsetMax = new Vector2(-8, -4);
        return new MessageRow
        {
            Root = root, MessageLine = messageLine, Phase = phase, LeftRule = left, RightRule = right,
            Line = line, Speaker = speaker, BodySize = bodySize, Portrait = portrait,
            Bubble = bubble.GetComponent<Image>(), BubbleSize = bubbleSize, Text = text
        };
    }

    private static Image CreatePhaseRule(RectTransform divider, bool right)
    {
        var rule = Play2UGui.Rect(right ? "Right Rule" : "Left Rule", divider, Vector2.zero, Vector2.zero);
        rule.anchorMin = new Vector2(right ? .5f : 0, .5f);
        rule.anchorMax = new Vector2(right ? 1f : .5f, .5f);
        rule.offsetMin = new Vector2(right ? 43f : 8f, -.5f);
        rule.offsetMax = new Vector2(right ? -8f : -43f, .5f);
        return Play2UGui.Image(rule, Color.white);
    }

    private void Send(bool fromKeyboard)
    {
        if (table.AccusationPlaying) return;
        if (packet?.hasGame != true || !send.interactable || string.IsNullOrWhiteSpace(input.text)) return;
        // A Korean IME may consume Return to confirm the current syllable.
        // The mouse path already commits composition when the input loses focus.
        if (fromKeyboard && !string.IsNullOrEmpty(Input.compositionString)) return;
        focusRequested = true;
        bool toDealer = dealer.isOn && canRequest;
        requestExpiredOnSend = dealer.isOn && !toDealer;
        dealerReceiptUntil = 0;
        pendingSince = Time.unscaledTime;
        pendingId = System.Guid.NewGuid().ToString("N");
        pendingText = input.text;
        RefreshComposer();
        if (!table.Submit(new HoldemWireRequest
        {
            type = "chat", id = pendingId, text = pendingText.Trim(), toDealer = toDealer,
            handId = packet.game.handId, street = packet.game.street, version = packet.game.version,
            windowId = toDealer ? packet.ownUtterances.windowId : null
        }))
        {
            if (pendingId == null) return;
            pendingId = pendingText = null;
            ShowDealerFeedback("전송 실패, 다시 시도");
        }
    }

    private void ReceiveChat(HoldemWireResponse response)
    {
        if (response.id != pendingId || pendingId == null) return;
        if (response.accepted)
        {
            if (response.hasUtteranceReceipt && response.utteranceError == "None" && packet?.hasGame == true)
            {
                requestHand = packet.game.handId;
                requestText = pendingText.Trim();
                requestBoardCount = packet.game.board.Length;
                dealerFeedback = "요청 접수, 공개 대기";
                dealerReceiptUntil = Time.unscaledTime + 4f;
            }
            else if (response.hasUtteranceReceipt)
            {
                dealerFeedback = "요청 종료, 채팅만 전송됨";
                dealerReceiptUntil = Time.unscaledTime + 4f;
            }
            else if (requestExpiredOnSend)
            {
                dealerFeedback = "요청 종료, 일반 채팅 전송됨";
                dealerReceiptUntil = Time.unscaledTime + 4f;
            }
            input.SetTextWithoutNotify("");
            dealer.SetIsOnWithoutNotify(false);
        }
        else
        {
            dealerFeedback = "전송 실패, 다시 시도";
            dealerReceiptUntil = Time.unscaledTime + 4f;
        }
        pendingId = pendingText = null;
        deliveryUnconfirmed = false;
        RefreshComposer();
        if (!recordsOpen && EventSystem.current?.currentSelectedGameObject == input.gameObject)
            focusRequested = true;
    }

    private void RefreshComposer()
    {
        if (sendLabel == null) return;
        bool pending = pendingId != null;
        bool expired = dealer.isOn && !canRequest;
        input.readOnly = pending;
        dealer.interactable = !pending && (canRequest || dealer.isOn);
        send.interactable = !pending && !string.IsNullOrWhiteSpace(input.text);
        sendLabel.text = pending ? "전송 중" : "전송";
        sendLabel.color = village && !send.interactable ? Play2HudArt.MarketMuted : ChatText;
        if (send.targetGraphic != null)
            send.targetGraphic.color = village
                ? send.interactable ? Play2UGui.Hex("496751") : Play2UGui.Hex("29352D")
                : send.interactable ? Play2UGui.Hex("3F6657") : Play2UGui.Hex("354543");
        requestHint.color = dealer.isOn ? Play2HudArt.MarketAccent : Play2HudArt.MarketMuted;
        requestHint.text = pending ? "전송 확인 중"
            : deliveryUnconfirmed ? "전송 여부를 확인해 주세요"
            : dealerReceiptUntil > 0 ? dealerFeedback
            : expired ? "지금 보내면 일반 채팅"
            : dealer.isOn ? "공개 채팅에도 표시"
            : canRequest ? "단계당 한 번" : "";
        if (input.placeholder is TMP_Text placeholder)
            placeholder.text = dealer.isOn ? "예: 8 한 장만" : "Enter로 대화하기";
        bool finished = packet?.game != null && (packet.game.hasResult || packet.game.street >= (int)HoldemStreet.River);
        dealerLabel.text = dealer.isOn ? "딜러 요청 켜짐" : canRequest ? "딜러 요청" : finished ? "요청 종료" : "요청 대기";
        inputFocus.effectColor = dealer.isOn ? Play2UGui.Hex("F5B96C")
            : village ? Play2HudArt.MarketEdge : Play2UGui.Gold;
        if (village)
        {
            Play2HudArt.Apply(dealerBackground, dealer.isOn ? "MarketPrimary" : canRequest ? "MarketButton" : "MarketSeat");
            dealerLabel.color = dealer.isOn ? Play2HudArt.MarketActionInk
                : canRequest ? Play2HudArt.MarketInk : Play2HudArt.MarketMuted;
        }
        else
        {
            dealerBackground.sprite = null;
            dealerBackground.type = Image.Type.Simple;
            dealerLabel.color = dealer.isOn ? Play2UGui.Ink : canRequest ? ChatText : Play2UGui.Hex("B4BEB3");
            dealerBackground.color = dealer.isOn ? Play2UGui.Gold : canRequest ? Play2UGui.PineInset : Play2UGui.Hex("2C3833");
        }
    }
}
