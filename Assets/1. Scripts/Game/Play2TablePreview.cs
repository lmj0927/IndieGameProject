using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using MoreMountains.Feedbacks;
using MoreMountains.Tools;
using Poker.Application;
using Poker.Transport;
using UnityEngine;
using UnityEngine.InputSystem;
using HoldemSeatStatus = Poker.Foundation.HoldemSeatStatus;

public sealed class Play2TablePreview : MonoBehaviour
{
    internal enum ShowdownBeat { None, Waiting, Reveal, Award, Finished }
    internal ShowdownBeat Showdown { get; private set; }
    internal int AwardIndex { get; private set; }
    internal Play2SettlementSummary.ShowdownAward CurrentAward => awards.Length == 0 ? null : awards[AwardIndex];
    internal int[] HighlightSeats => CurrentAward?.Seats ?? Array.Empty<int>();
    internal int HighlightSeat => HighlightSeats.Length == 0 ? 0 : HighlightSeats[0];
    private Play2SettlementSummary.ShowdownAward[] awards = Array.Empty<Play2SettlementSummary.ShowdownAward>();
    private Play2ShowdownCards showdownCards;
    private Play2RabbitCards rabbitCards;
    // Includes the time it takes to lay the cards down. Leave the final hand in view before announcing the pot.
    private const float ShowdownLeadIn = .93f;
    private const float BetweenHandReveals = 1.35f;
    private const float LastHandReadTime = 1.65f;
    private const float RunoutHandLeadIn = .62f, RunoutLastHandRead = .92f;
    private const float RunoutRiverRead = 1.26f;
    private float beatUntil;
    private int[] revealOrder = Array.Empty<int>();
    private int openedHands;
    private int[] showdownSeats = Array.Empty<int>();
    private float showdownZoom, showdownStarted = -1f;
    internal bool ShowdownFocused => showdownSeats.Length >= 2 && (
        lockedRunout && state?.game?.hasResult == false
        || Showdown is ShowdownBeat.Reveal or ShowdownBeat.Award
        || Showdown == ShowdownBeat.Waiting && (lockedRunout || !IsDealing && !IsBetting));
    internal float ShowdownIntroAge => showdownStarted < 0 ? float.PositiveInfinity : Time.unscaledTime - showdownStarted;
    private Quaternion FeltFacing => Quaternion.Euler(0f, SeatEye.eulerAngles.y, 0f);

    internal bool TryShowdownLabelPoint(int seat, out Vector3 point)
    {
        int slot = Array.IndexOf(showdownSeats, seat);
        point = default;
        if (slot < 0 || grips[seat - 1]?.RestingFaceUp != true || showdownZoom < .78f) return false;
        Vector3 world = ShowdownHandCenter(slot) + FeltFacing * new Vector3(0, .01f, -.123f);
        point = seatCamera.WorldToViewportPoint(world);
        return point.z > 0;
    }

    private Vector3 ShowdownHandCenter(int slot)
    {
        float spacing = showdownSeats.Length == 2 ? .32f : .242f;
        float x = (slot - (showdownSeats.Length - 1) * .5f) * spacing;
        return tabletop.position + FeltFacing * new Vector3(x, .010f, -.281f);
    }

    private int[] ViewerRelativeShowdownSeats(IEnumerable<int> seats) =>
        seats.OrderBy(seat => (seat - viewer + players.Length) % players.Length).ToArray();
    private bool lockedRunout;
    private int shownRunoutSeats;
    private float runoutBoardAfter;
    internal bool LockedRunout => lockedRunout;
    internal int VisibleShowdownMask
    {
        get
        {
            int mask = 0;
            foreach (int seat in showdownSeats)
                if (grips[seat - 1]?.RestingFaceUp == true) mask |= 1 << seat;
            return mask;
        }
    }
    internal bool IsRunoutHandShown(int seat) => (shownRunoutSeats & (1 << seat)) != 0;
    internal int VisibleBoardCount
    {
        get
        {
            int count = 0;
            while (count < boardCards.Length && boardCards[count] != null) count++;
            return count;
        }
    }
    internal int RevealingSeat => Showdown == ShowdownBeat.Reveal && openedHands > 0 ? revealOrder[openedHands - 1] : 0;
    internal bool IsHandShown(int seat)
    {
        if (Showdown is ShowdownBeat.Award or ShowdownBeat.Finished) return true;
        return Array.IndexOf(revealOrder, seat, 0, openedHands) >= 0;
    }
    private readonly MeshRenderer[] chairs = new MeshRenderer[4];
    private MeshRenderer firstPersonChair;
    private UnityEngine.Rendering.ShadowCastingMode chairShadows;
    private readonly Play2AllInPosture[] postures = new Play2AllInPosture[4];
    [SerializeField] private Camera seatCamera;
    [SerializeField] private Transform tabletop;
    [SerializeField] private GameObject[] players;
    [SerializeField] private Transform[] eyes;
    [SerializeField] private CardVisual cardPrefab;
    [SerializeField] private Material requestMarkerMaterial;
    [SerializeField] private Material chipMaterial;
    [SerializeField] private Play2FrontEnd frontEnd;
    [SerializeField] private GameObject[] emoteCharacters;

    private const float BoardScale = 1.62f, BoardSpacing = .149f, BoardTilt = 18f, BoardZ = -.045f;
    private static float BoardEdgeRise => .060f * BoardScale * Mathf.Sin(BoardTilt * Mathf.Deg2Rad);
    private const float BoardSlideDuration = .36f, BoardBackHold = .7f, BoardFlipDuration = .27f;
    private const float ReadBoardBetweenStreets = .46f;
    private readonly float[] boardLandedAt = new float[5];
    private readonly List<CardVisual> cards = new List<CardVisual>(13);
    private readonly CardVisual[] boardCards = new CardVisual[5];
    private readonly LineRenderer[] requestMarkers = new LineRenderer[5];
    private readonly HashSet<int> dealtSeats = new HashSet<int>();
    private readonly Play2CardGrip[] grips = new Play2CardGrip[4];
    private Play2RoomSession session;
    private HoldemRoomPacket state;
    private string handId;
    private int viewer, board;
    private Play2TableChips chips;
    private Play2TableAudio tableAudio;
    private Play2MatchFinale finale;
    private bool liveFinalHand, groupStarted, tookPhoto;
    internal Play2MatchFinale.Beat FinaleBeat => finale?.Stage ?? Play2MatchFinale.Beat.None;
    internal void BeginFinale()
    {
        if (finale.Active || state?.game?.isOver != true || state.game.sessionWinner < 1
            || state.game.sessionWinner > players.Length) return;
        finale.Begin(state, liveFinalHand);
        // The fold winner may still be holding an unrevealed hand. Put it down with its back up.
        foreach (var grip in grips) grip?.Fold(liveFinalHand);
    }

    internal void CyclePhotoPose()
    {
        if (finale?.Stage >= Play2MatchFinale.Beat.Portrait && state.hasChat && !ActionPending)
            Submit(new HoldemWireRequest { type = "chat", text = finale.NextPoseMessage(viewer) });
    }
    private Play2TableReactions reactions;
    private Play2AccusationScene accusation;
    private bool wasAccusationPlaying;
    internal bool AccusationPlaying => accusation?.Playing == true;
    internal bool PresentsVerdict(HoldemTurnAccusationPacket verdict) => accusation?.Shows(verdict) == true;
    internal float AccusationFinishAt => accusation?.FinishAt ?? 0f;
    private Play2TableAtmosphere atmosphere;
    private Material cardFaceMaterial, boardFaceMaterial, curvedPaper;
    private readonly Play2FaceContact[] faces = new Play2FaceContact[4];
    private readonly Transform[] heads = new Transform[4];
    private readonly Quaternion?[] headBeforeLook = new Quaternion?[4];
    private const float RemoteLookSmoothTime = .14f;
    private readonly float[] seatLookYaw = new float[4];
    private readonly float[] seatLookVelocity = new float[4];
    private float lookYaw;
    private float playViewportLeft;
    private bool looking;
    private Play2TableEmotes emotes;
    private Transform SeatEye => eyes[Mathf.Max(0, viewer - 1)];
    internal bool RabbitRevealed => rabbitCards.Revealed;
    internal bool RabbitVisible => rabbitCards.Visible;
    internal void SetRabbitVisible(bool visible) => rabbitCards.Visible = visible;
    internal Vector3 RabbitLabelPoint => seatCamera.WorldToViewportPoint(rabbitCards.LabelPoint);
    internal void PresentRabbit(int count, int[] values, bool visible)
    {
        int firstSlot = state?.game?.board?.Length ?? 0;
        float centerSlot = firstSlot + (count - 1) * .5f;
        var facing = FeltFacing;
        Vector3 center = facing * new Vector3((centerSlot - 2f) * BoardSpacing, .009f, BoardZ);
        rabbitCards.Present(count, values, facing, center, BoardSpacing, DealOrigin, visible);
    }
    internal bool RabbitCardAt(Vector2 position) => rabbitCards.Contains(seatCamera, position);
    internal void SetRabbitHover(bool hover) => rabbitCards.SetHover(hover);
    internal float BoardTopViewportY => seatCamera.WorldToViewportPoint(tabletop.position
        + Vector3.ProjectOnPlane(SeatEye.forward, Vector3.up).normalized
            * (BoardZ + .060f * BoardScale * Mathf.Cos(BoardTilt * Mathf.Deg2Rad))
        + Vector3.up * (.004f + 2f * BoardEdgeRise)).y;
    internal Vector3 TableCenter => tabletop.position;
    internal Vector3 PlayerLabelViewport(int seat)
    {
        if (faces[seat - 1].TryLabelPoint(seatCamera, out var point)) return point;
        var head = heads[seat - 1];
        return seatCamera.WorldToViewportPoint(head.position + Vector3.up * .23f);
    }
    private Transform deck;
    private static readonly Vector3 DeckRest = new(.29f, .016f, .29f);
    private Vector3 DealOrigin => deck.TransformPoint(Vector3.up * .022f);
    private float animationUntil;
    private float nextPreviewAction;

    internal void SetViewportLeft(float left)
    {
        playViewportLeft = left;
        ApplyViewport();
    }

    private void ApplyViewport()
    {
        float left = AccusationPlaying ? 0f : playViewportLeft;
        seatCamera.rect = new Rect(left, 0, 1f - left, 1f);
    }

    private void LateUpdate()
    {
        if (chips == null) return;
        if (finale?.InGroup == true)
        {
            if (!groupStarted)
            {
                groupStarted = true;
                reactions.Release();
            }
            if (seatCamera.pixelHeight > 0) seatCamera.aspect = (float)seatCamera.pixelWidth / seatCamera.pixelHeight;
            chips.FrameShowdown(FeltFacing, 0f);
            atmosphere.LightPortrait(state.game.sessionWinner);
            finale.Frame(state);
            rabbitCards.Animate(tableAudio.CardFlip);
            frontEnd.AlignRabbitCaption();
            if (liveFinalHand && !tookPhoto && finale.Stage >= Play2MatchFinale.Beat.Portrait)
            {
                tookPhoto = true;
                tableAudio.TakePhoto();
            }
            if (firstPersonChair != null && players[viewer - 1].activeSelf) SetFirstPersonChair(null);
            return;
        }
        bool cinematic = AccusationPlaying;
        int stageSeat = accusation.RevealedTarget > 0 ? accusation.RevealedTarget : accusation.Accuser;
        if (viewer > 0 && (cinematic || wasAccusationPlaying))
            players[viewer - 1].SetActive(cinematic && accusation.Age >= .30f
                && accusation.Age < Play2AccusationScene.Duration - .47f
                && (!accusation.IsStage || stageSeat == viewer));
        wasAccusationPlaying = cinematic;
        float standFraming = 0f;
        float peek = viewer > 0 ? grips[viewer - 1]?.PeekFocus ?? 0f : 0f;
        if (viewer > 0 && postures[viewer - 1] != null)
        {
            for (int i = 0; i < postures.Length; i++)
            {
                bool accusing = cinematic && i + 1 == accusation.Accuser && !accusation.IsStage;
                postures[i].Animate(i + 1 == viewer && !cinematic, chips.WaitToStand(i), accusing);
                if (i + 1 != viewer)
                {
                    postures[i].LeanIntoPush(chips.PushTime(i), tabletop.position);
                    standFraming = Mathf.Max(standFraming, postures[i].Weight);
                }
            }
            chips.FitPushToArms(grips);
            var eye = eyes[viewer - 1];
            float lift = postures[viewer - 1].Weight;
            Vector3 behind = -Vector3.ProjectOnPlane(eye.forward, Vector3.up).normalized;
            float pushTime = chips.PushTime(viewer - 1);
            float lean = grips[viewer - 1]?.ReachOverTable ?? 0f;
            if (pushTime >= 0f) lean = Mathf.Max(lean, Mathf.SmoothStep(0, 1, pushTime / .36f)
                * (1f - Mathf.SmoothStep(0, 1, (pushTime - .64f) / .58f)));
            seatCamera.transform.SetPositionAndRotation(eye.position + behind * (.12f - .21f * lean - .090f * peek)
                + Vector3.up * (.035f + .11f * lift + .045f * lean - .055f * peek),
                Quaternion.AngleAxis(lookYaw, Vector3.up) * eye.rotation
                * Quaternion.Euler(3.5f * lift - lean + 6f * peek, 0f, 0f));
        }
        if (seatCamera.pixelHeight > 0) seatCamera.aspect = (float)seatCamera.pixelWidth / seatCamera.pixelHeight;
        float aspect = Mathf.Min(seatCamera.aspect, 16f / 9f);
        seatCamera.fieldOfView = Camera.HorizontalToVerticalFieldOfView(
            Camera.VerticalToHorizontalFieldOfView(69f + standFraming * 4f - 8f * peek, 16f / 9f), aspect);
        for (int i = 0; i < grips.Length; i++)
        {
            float push = chips.PushTime(i);
            grips[i]?.UpdatePose(postures[i].Rise, push, push >= 0f ? chips.PushPalm(push, true) : default);
            if (i + 1 != viewer && players[i].activeInHierarchy)
                postures[i].RestEmptyArms(grips[i]?.RestingFaceUp == true && push < 0 && !reactions.PlayingReaction(i), tabletop.position);
        }
        if (cinematic)
        {
            FrameAccusation();
            grips[viewer - 1]?.HideOwnHandForShot();
        }
        else
        {
            atmosphere.AccusationStage(false, 0, 0, heads);
            FrameShowdown();
        }
        rabbitCards.Animate(tableAudio.CardFlip);
        if (Showdown is ShowdownBeat.Award or ShowdownBeat.Finished) LiftWinningCards();
        reactions?.Animate();
        chips?.UpdateHands();
        for (int i = 0; i < heads.Length; i++)
        {
            if (i + 1 == viewer)
            {
                seatLookYaw[i] = lookYaw;
                continue;
            }
            if (!players[i].activeInHierarchy || heads[i] == null)
            {
                seatLookYaw[i] = seatLookVelocity[i] = 0f;
                continue;
            }
            if (Time.unscaledDeltaTime > 0f)
                seatLookYaw[i] = Mathf.SmoothDampAngle(seatLookYaw[i], session.ReadLook(i + 1), ref seatLookVelocity[i],
                    RemoteLookSmoothTime, Mathf.Infinity, Time.unscaledDeltaTime);
            if (Mathf.Approximately(seatLookYaw[i], 0f) || reactions.PlayingReaction(i)) continue;
            var head = heads[i];
            headBeforeLook[i] = head.localRotation;
            head.rotation = Quaternion.AngleAxis(seatLookYaw[i], Vector3.up) * head.rotation;
        }
        emotes?.Animate(viewer, seatLookYaw, chips, reactions);
        reactions?.AnimateAccusation(cinematic ? accusation.Accuser : 0, cinematic ? accusation.Age : 0f);
        frontEnd.AlignTableLabels();
    }

    private void Start()
    {
        session = Play2RoomSession.Current;
        if (session == null)
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene(Play2RoomSession.TitleScene);
            return;
        }

        // The scene was laid out for heads-up first, with seat 2 opposite seat 1.
        // Keep the avatars assigned in the lobby and move their whole poses around the table.
        if (session.State?.rules?.seatCapacity >= 3)
        {
            Vector3 centre = tabletop.position;
            Vector3 from = Vector3.ProjectOnPlane(eyes[1].position - centre, Vector3.up);
            Vector3 to = Vector3.ProjectOnPlane(eyes[2].position - centre, Vector3.up);
            float angle = Vector3.SignedAngle(from, to, Vector3.up);
            players[1].transform.RotateAround(centre, Vector3.up, angle);
            players[2].transform.RotateAround(centre, Vector3.up, -angle);
            (eyes[1], eyes[2]) = (eyes[2], eyes[1]);
        }
        showdownCards = new Play2ShowdownCards();
        finale = new Play2MatchFinale(players, eyes, tabletop, seatCamera);
        for (int i = 0; i < players.Length; i++)
        {
            var animator = players[i].GetComponent<Animator>();
            heads[i] = animator.GetBoneTransform(HumanBodyBones.Head);
            faces[i] = new Play2FaceContact(players[i].GetComponentInChildren<SkinnedMeshRenderer>(true),
                heads[i]);
            postures[i] = new Play2AllInPosture(animator);
            chairs[i] = GameObject.Find("Table Chair " + (i + 1))?.GetComponent<MeshRenderer>();
        }
        chips = new GameObject("Table pot").AddComponent<Play2TableChips>();
        chips.transform.SetParent(tabletop, false);
        tableAudio = gameObject.AddComponent<Play2TableAudio>();
        atmosphere = gameObject.AddComponent<Play2TableAtmosphere>();
        atmosphere.Initialize(tabletop, players, eyes);
        cardFaceMaterial = Resources.Load<Material>("TablePresentation/CardFace");
        boardFaceMaterial = Resources.Load<Material>("TablePresentation/CommunityCardFace");
        rabbitCards = new Play2RabbitCards(tabletop, cardPrefab, boardFaceMaterial);
        curvedPaper = Resources.Load<Material>("TablePresentation/PeekPaper");
        chips.Initialize(eyes, chipMaterial, players, faces, seatCamera.transform, tableAudio);
        deck = new GameObject("Dealer deck").transform;
        deck.SetParent(tabletop, false);
        deck.localPosition = DeckRest;
        var template = cardPrefab.transform.Find("Back");
        for (int i = 0; i < 4; i++)
        {
            var back = Instantiate(template, deck, false);
            back.localPosition = new Vector3(i * .0008f, i * .0035f, 0);
            back.localRotation = Quaternion.Euler(0, -16f, 180f) * template.localRotation;
            back.localScale = template.localScale * 1.45f;
        }
        frontEnd.Initialize(this);
        accusation = new Play2AccusationScene((RectTransform)frontEnd.HudRoot.parent, frontEnd.Font);
        reactions = new Play2TableReactions(this, players, eyes, seatCamera, frontEnd.HudRoot, frontEnd.Font, chips);
        if (emoteCharacters?.Length == players.Length)
        {
            emotes = new Play2TableEmotes(players, emoteCharacters, eyes, transform, seatCamera.transform, frontEnd.HudCanvas,
                frontEnd.Font, index => session.SendEmote(index + 1, Mathf.RoundToInt(lookYaw)));
            session.EmoteReceived += PlayEmote;
        }
        SetState(session.State);
    }

    private void PlayEmote(int seat, int emote, int _)
    {
        if (state?.game?.hasResult == false && !finale.Active) emotes.Play(seat, emote, viewer);
    }

    internal bool WatchingPractice => session != null && session.WatchingPractice;
    internal void WatchRemainingPractice() => session?.WatchRemainingPractice();
    internal bool IsPractice => session != null && session.IsLocal;
    internal void NewPracticeAfterBust(string hand) => session?.NewPracticeAfterBust(hand);
    internal bool IsHost => session != null && session.IsHost;
    internal bool ActionPending => session != null && session.ActionPending;
    private int pendingBoard, waitingForSweep;
    internal bool WaitingToReveal => waitingForSweep > 0;
    internal bool IsDealing => pendingBoard > 0 || Time.time < animationUntil;
    internal bool IsBetting => chips.IsAnimating;
    internal void ShowPayout(int seat, long amount, bool animate)
    {
        chips.ShowPayout(seat, amount, animate);
        if (Showdown == ShowdownBeat.None) reactions.ShowWinner(seat, false, animate);
    }
    internal void PlayTurnSound() => tableAudio.YourTurn();
    internal void PlayResultSound() => tableAudio.HandEnd();
    internal void PlayAccusationSound(bool caught) => tableAudio.Accusation(caught);

    private void Update()
    {
        if (session == null) return;
        emotes?.Restore();
        // Remove last frame's presentation offset before the Animator evaluates.
        for (int i = 0; i < heads.Length; i++)
            if (headBeforeLook[i] is Quaternion rest)
            {
                heads[i].localRotation = rest;
                headBeforeLook[i] = null;
            }
        finale?.RestoreGaze();
        chips?.RestoreFlinch();
        foreach (var pose in postures) pose?.Restore();
        HoldemRoomPacket display = accusation.Present(state, session.State, reactions.BeginAccusation, tableAudio.AccusationCall);
        bool cinematic = AccusationPlaying;
        SetState(display);
        if (cinematic != wasAccusationPlaying) ApplyViewport();
        frontEnd.ShowCinematic(cinematic);
        if (!cinematic) AdvanceShowdown();
        bool focus = !cinematic && ShowdownFocused;
        if (focus && showdownStarted < 0)
        {
            showdownStarted = Time.unscaledTime;
            tableAudio.BeginShowdown();
        }
        else if (!focus) showdownStarted = -1f;
        tableAudio.SetMusic(state?.hasGame == true && !atmosphere.IsIndoor, focus, VisibleBoardCount, cinematic);
        if (cinematic)
        {
            looking = false;
            frontEnd.Present(state, session.Status, true);
            return;
        }
        if (IsPractice && !IsDealing && Time.time >= nextPreviewAction
            && !frontEnd.WaitingForSpectatorRequest() && session.PlayPreviewOpponent())
            nextPreviewAction = Time.time + 0.65f;
        bool chatHasInput = frontEnd.CaptureChatInput();
        bool wheelOpen = emotes?.TickWheel(!chatHasInput && !reactions.IsOpen && !finale.Active
            && state?.game?.hasResult == false && frontEnd.CanOpenEmotes) == true;
        bool reactionOpen = !chatHasInput && !wheelOpen && !finale.InGroup && reactions.HandlePointer();
        frontEnd.Present(state, session.Status, chatHasInput || reactionOpen || wheelOpen);
        var mouse = Mouse.current;
        if (mouse == null || !mouse.rightButton.isPressed || !Application.isFocused || !frontEnd.CanLookAround
            || chatHasInput || reactionOpen || wheelOpen || finale.Active || focus || state?.hasGame != true)
            looking = false;
        else if (mouse.rightButton.wasPressedThisFrame)
            looking = seatCamera.pixelRect.Contains(mouse.position.ReadValue())
                && UnityEngine.EventSystems.EventSystem.current?.IsPointerOverGameObject() != true;
        else if (looking)
            lookYaw = Mathf.Clamp(lookYaw + mouse.delta.ReadValue().x * .18f, -Poker.Online.FusionClient.MaxLookYaw,
                Poker.Online.FusionClient.MaxLookYaw);
        session.SendLook(finale.Active || focus ? 0 : Mathf.RoundToInt(lookYaw));
        if (!chatHasInput && !wheelOpen && !IsDealing && state?.game?.hasResult != true && mouse?.leftButton.wasPressedThisFrame == true
            && UnityEngine.EventSystems.EventSystem.current?.IsPointerOverGameObject() != true
            && seatCamera.pixelRect.Contains(mouse.position.ReadValue())
            && viewer > 0 && grips[viewer - 1] != null && grips[viewer - 1].Contains(mouse.position.ReadValue(), seatCamera))
            grips[viewer - 1].Inspect(!grips[viewer - 1].IsInspecting);
    }

    private void FrameAccusation()
    {
        float age = accusation.Age;
        bool stage = accusation.IsStage;
        var caller = heads[accusation.Accuser - 1];
        int respondent = accusation.RevealedTarget;
        Vector3 line = Vector3.ProjectOnPlane(TableCenter - caller.position, Vector3.up).normalized;
        Vector3 across = Vector3.Cross(Vector3.up, line);
        // Keep the lens on the table side of the adjacent seats.
        Vector3 left = -players[accusation.Accuser - 1].transform.right;
        if (Vector3.Dot(left, across) < 0f) across = -across;
        Vector3 point = caller.position + line * .24f - Vector3.up * .20f;
        Vector3 offset = across * .76f + line * 1.19f + Vector3.up * .30f;
        if (stage)
        {
            var focus = respondent > 0 ? heads[respondent - 1] : caller;
            Vector3 inward = Vector3.ProjectOnPlane(TableCenter - focus.position, Vector3.up).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, inward);
            float approach = Mathf.InverseLerp(Play2AccusationScene.StageAt, Play2AccusationScene.RevealAt, age);
            point = focus.position - Vector3.up * .04f;
            offset = inward * Mathf.Lerp(1.62f, 1.50f, approach) + side * .26f + Vector3.up * .25f;
        }
        Vector3 position = point + offset;
        float enter = Mathf.SmoothStep(0f, 1f, age / .30f);
        float leave = Mathf.SmoothStep(0f, 1f, (Play2AccusationScene.Duration - age) / .47f);
        float weight = enter * leave;
        var t = seatCamera.transform;
        t.SetPositionAndRotation(Vector3.Lerp(t.position, position, weight),
            Quaternion.Slerp(t.rotation, Quaternion.LookRotation(point - position), weight));
        seatCamera.fieldOfView = Mathf.Lerp(seatCamera.fieldOfView, accusation.IsStage ? 54f : 55f, weight);
        atmosphere.AccusationStage(stage, accusation.Accuser, respondent, heads);
    }

    private void FrameShowdown()
    {
        bool focused = ShowdownFocused;
        showdownZoom = Mathf.MoveTowards(showdownZoom, focused ? 1f : 0f, Time.unscaledDeltaTime / .62f);
        float blend = Mathf.SmoothStep(0, 1, showdownZoom);
        if (blend > 0f)
        {
            Vector3 forward = FeltFacing * Vector3.forward;
            Vector3 overhead = tabletop.position - forward * .25f + Vector3.up * 1.18f;
            Vector3 focus = tabletop.position - forward * .097f;
            Quaternion angle = Quaternion.LookRotation(focus - overhead, forward);
            var cameraPose = seatCamera.transform;
            cameraPose.SetPositionAndRotation(Vector3.Lerp(cameraPose.position, overhead, blend),
                Quaternion.Slerp(cameraPose.rotation, angle, blend));
            float fit = Camera.HorizontalToVerticalFieldOfView(62f, seatCamera.aspect);
            seatCamera.fieldOfView = Mathf.Lerp(seatCamera.fieldOfView, Mathf.Max(46f, fit), blend);
        }
        Vector3 farEdge = FeltFacing * new Vector3(-.28f, DeckRest.y, .27f);
        deck.localPosition = Vector3.Lerp(DeckRest, farEdge, blend);
        chips.FrameShowdown(FeltFacing, blend);
        for (int i = 0; i < grips.Length; i++)
        {
            var grip = grips[i];
            if (i + 1 == viewer) grip?.SetViewArmHidden(blend > .18f);
            if (grip?.RestingFaceUp != true) continue;
            int slot = Array.IndexOf(showdownSeats, i + 1);
            grip.PresentOnFelt(slot >= 0 ? ShowdownHandCenter(slot) : default, FeltFacing, slot >= 0 ? blend : 0f);
        }
    }

    internal int ChipAimSeat => reactions?.AimSeat ?? 0;
    internal void ToggleChipAim(int seat) => reactions?.ToggleAim(seat);

    internal bool Submit(HoldemWireRequest request)
    {
        if (AccusationPlaying) return false;
        if (request.type == "act") request.chipAimSeat = ChipAimSeat;
        if (session == null || !session.Submit(request)) return false;
        if (request.type == "act") reactions?.ClearAim();
        return true;
    }
    internal void StartHand() => session?.StartHand();
    internal void ToggleRematchReady() => session?.ToggleRematchReady();
    internal void RestartMatch() => session?.RestartMatch();
    internal void Leave() => session?.Leave();

    private void SetState(HoldemRoomPacket packet)
    {
        if (ReferenceEquals(state, packet) && viewer != 0) return;
        var previous = state;
        chips.Present(state, packet);
        deck.gameObject.SetActive(packet?.hasGame == true);
        state = packet;
        int viewerSeat = state?.viewerSeat ?? 1;
        if (viewerSeat != viewer)
        {
            ClearCards();
            viewer = viewerSeat;
            lookYaw = 0f;
            Array.Clear(seatLookYaw, 0, seatLookYaw.Length);
            Array.Clear(seatLookVelocity, 0, seatLookVelocity.Length);
            var eye = eyes[viewer - 1];
            seatCamera.transform.SetPositionAndRotation(eye.position, eye.rotation);
            seatCamera.transform.position += -Vector3.ProjectOnPlane(eye.forward, Vector3.up).normalized * .20f + Vector3.up * .035f;
            seatCamera.fieldOfView = 65;
        }
        var game = state?.hasGame == true ? state.game : null;
        bool sameHand = game != null && previous?.hasGame == true && previous.sessionId == packet.sessionId
            && game.handId == previous.game.handId && viewerSeat == previous.viewerSeat;
        if (!sameHand || (game?.hasResult == true && previous?.game?.hasResult != true)) emotes?.Reset();
        if (!sameHand)
        {
            finale.Reset();
            groupStarted = liveFinalHand = tookPhoto = false;
        }
        if (game?.isOver == true && sameHand && !previous.game.hasResult) liveFinalHand = true;
        if (!groupStarted)
        {
            SetFirstPersonChair(chairs[viewer - 1]);
            for (int i = 0; i < players.Length; i++)
                players[i].SetActive(i + 1 != viewer && (state == null || state.members.Any(m => m.seat == i + 1 && m.connected)));
        }
        bool showdown = game?.hasResult == true && game.result?.kind == (int)Poker.Foundation.HoldemResultKind.Showdown;
        if (!showdown)
        {
            Showdown = ShowdownBeat.None;
            openedHands = 0;
            revealOrder = Array.Empty<int>();
            awards = Array.Empty<Play2SettlementSummary.ShowdownAward>();
            AwardIndex = 0;
        }
        else if (!sameHand || !previous.game.hasResult)
        {
            Showdown = sameHand ? ShowdownBeat.Waiting : ShowdownBeat.Finished;
            beatUntil = Time.unscaledTime + ShowdownLeadIn;
            awards = Play2SettlementSummary.ShowdownAwards(game);
            revealOrder = Play2SettlementSummary.RevealOrder(packet);
            openedHands = sameHand && !lockedRunout ? 0 : revealOrder.Length;
            AwardIndex = 0;
        }
        atmosphere.Present(packet, Showdown, RevealingSeat, HighlightSeats);
        for (int i = 0; i < postures.Length; i++)
        {
            var seat = game?.seats.FirstOrDefault(s => s.seat == i + 1);
            bool paidAll = packet?.hasHistory == true && packet.history?.entries?.Any(e => e.seat == i + 1 && e.allIn) == true;
            postures[i].AllIn = seat?.dealtIn == true && seat.status != (int)HoldemSeatStatus.Folded &&
                (seat.status == (int)HoldemSeatStatus.AllIn || showdown && (paidAll || sameHand && postures[i].AllIn));
        }
        if (handId != game?.handId)
        {
            ClearCards();
            handId = game?.handId;
        }
        if (game == null) return;
        if (showdown && sameHand && !previous.game.hasResult)
            showdownSeats = ViewerRelativeShowdownSeats(revealOrder);
        var seatsInHand = game.seats.Where(seat => seat.dealtIn).ToArray();
        for (int i = 0; i < seatsInHand.Length; i++)
        {
            var seat = seatsInHand[i];
            bool own = seat.seat == viewer;
            int player = seat.seat - 1;
            bool folded = seat.status == (int)HoldemSeatStatus.Folded;
            bool putDown = folded || game.rabbitCardCount > 0;
            bool revealed = IsHandShown(seat.seat) && Play2SettlementSummary.HasShowdownCards(seat);
            bool showFaces = own && !folded;
            if (showFaces && seat.visibleCards.Length < 2) continue;
            if (!dealtSeats.Add(seat.seat))
            {
                if (putDown)
                {
                    grips[player].Fold();
                    if (folded) grips[player].ShowFoldedCards(seat.shownFoldedCards);
                }
                else if (revealed) grips[player].Reveal(seat.visibleCards[0], seat.visibleCards[1]);
                continue;
            }

            float delay = i * 0.10f;
            float gap = seatsInHand.Length * 0.10f;
            CardVisual firstCard = CreateHoleCard(showFaces, showFaces ? seat.visibleCards[0] : 0);
            CardVisual secondCard = CreateHoleCard(showFaces, showFaces ? seat.visibleCards[1] : 0);
            grips[player] = new Play2CardGrip(players[player], own ? seatCamera.transform : null,
                tabletop, eyes[player], DealOrigin, firstCard, secondCard, delay, gap,
                showFaces && game.board.Length == 0 && !game.hasResult, curvedPaper, tableAudio.CardSlide);
            if (putDown)
            {
                grips[player].Fold(false);
                if (folded) grips[player].ShowFoldedCards(seat.shownFoldedCards);
            }
            else if (revealed) grips[player].Reveal(seat.visibleCards[0], seat.visibleCards[1], false);
            else animationUntil = Mathf.Max(animationUntil, Time.time + delay + Play2CardGrip.Duration(gap, showFaces && game.board.Length == 0 && !game.hasResult));
        }
        if (!lockedRunout && game.runoutHandsPublic && !game.hasResult)
        {
            var exposed = seatsInHand.Where(Play2SettlementSummary.HasShowdownCards)
                .OrderBy(seat => (seat.seat - viewer + players.Length) % players.Length).ToArray();
            if (exposed.Length >= 2)
            {
                lockedRunout = true;
                showdownSeats = ViewerRelativeShowdownSeats(exposed.Select(seat => seat.seat));
                float spacing = exposed.Length == 2 ? .82f : .64f;
                runoutBoardAfter = Time.unscaledTime + RunoutHandLeadIn + (exposed.Length - 1) * spacing + RunoutLastHandRead;
                StartCoroutine(RevealLockedRunout(exposed, spacing));
            }
        }
        ScheduleBoardCards(game.board.Length, sameHand);
        if (game.dealPending)
            ScheduleBoardCards(Mathf.Min(boardCards.Length, game.board.Length + game.pendingBoardCount), true);
        RefreshRequestMarkers();
        reactions.Present(packet);
        if (!sameHand && Showdown == ShowdownBeat.Finished) reactions.FinishShowdown(game, false);
    }

    private void AdvanceShowdown()
    {
        switch (Showdown)
        {
            case ShowdownBeat.Waiting:
                if (IsDealing || IsBetting)
                {
                    beatUntil = Time.unscaledTime + ShowdownLeadIn;
                    return;
                }
                if (Time.unscaledTime < beatUntil) return;
                if (lockedRunout)
                {
                    if (VisibleBoardCount == boardCards.Length && Time.time - boardLandedAt[^1] < RunoutRiverRead) return;
                    Showdown = ShowdownBeat.Award;
                    beatUntil = Time.unscaledTime + 1.6f;
                    ShowAwardWinners();
                    break;
                }
                Showdown = ShowdownBeat.Reveal;
                RevealNextHand();
                break;
            case ShowdownBeat.Reveal when Time.unscaledTime >= beatUntil:
                if (openedHands < revealOrder.Length)
                {
                    RevealNextHand();
                    break;
                }
                Showdown = ShowdownBeat.Award;
                beatUntil = Time.unscaledTime + 1.6f;
                ShowAwardWinners();
                break;
            case ShowdownBeat.Award when Time.unscaledTime >= beatUntil:
                if (AwardIndex + 1 < awards.Length)
                {
                    AwardIndex++;
                    ShowAwardWinners();
                    beatUntil = Time.unscaledTime + 1.45f;
                }
                else
                {
                    Showdown = ShowdownBeat.Finished;
                    reactions.FinishShowdown(state.game, true);
                    AwardIndex = 0;
                }
                break;
            default:
                return;
        }
        atmosphere.Present(state, Showdown, RevealingSeat, HighlightSeats);
    }

    private void ShowAwardWinners()
    {
        foreach (int seat in HighlightSeats) reactions.ShowWinner(seat, true, true);
    }

    private void RevealNextHand()
    {
        if (openedHands >= revealOrder.Length) { beatUntil = Time.unscaledTime; return; }
        int next = revealOrder[openedHands++];
        var seat = state.game.seats.First(s => s.seat == next);
        grips[next - 1]?.Reveal(seat.visibleCards[0], seat.visibleCards[1]);
        tableAudio.CardFlip();
        beatUntil = Time.unscaledTime + (openedHands == revealOrder.Length ? LastHandReadTime : BetweenHandReveals);
    }

    private void LiftWinningCards()
    {
        if (HighlightSeat == 0 || IsDealing) return;
        var game = state.game;
        if (!showdownCards.Ready)
        {
            for (int i = 0; i < game.board.Length; i++) if (boardCards[i] == null) return;
            foreach (var seat in game.seats)
                if (Play2SettlementSummary.IsPublicHand(seat) && grips[seat.seat - 1]?.RestingFaceUp != true) return;
            for (int i = 0; i < game.board.Length; i++) showdownCards.Add(boardCards[i], game.board[i]);
            foreach (var seat in game.seats)
                if (Play2SettlementSummary.IsPublicHand(seat)) grips[seat.seat - 1].AddRevealedCards(showdownCards, seat.visibleCards);
        }
        foreach (var seat in game.seats)
            if (seat.seat == HighlightSeat) { showdownCards.Animate(seat.revealedBestCards); break; }
    }

    private CardVisual CreateHoleCard(bool own, int cardId)
    {
        var card = Instantiate(cardPrefab, tabletop);
        card.transform.Find("Front").GetComponent<MeshRenderer>().sharedMaterial = cardFaceMaterial;
        cards.Add(card);
        if (own) SetCardValue(card, cardId);
        card.transform.Find("Front").gameObject.SetActive(false);
        card.transform.localScale = Vector3.one * (own ? 1.40f : 1.10f);
        card.gameObject.SetActive(false);
        return card;
    }

    internal static void SetCardValue(CardVisual card, int cardId)
    {
        var value = Poker.Foundation.Card.FromId(cardId);
        Suit suit = value.Suit switch
        {
            Poker.Foundation.Suit.Clubs => Suit.Club,
            Poker.Foundation.Suit.Diamonds => Suit.Diamond,
            Poker.Foundation.Suit.Hearts => Suit.Heart,
            _ => Suit.Spade
        };
        card.SetCard(new Card(value.Rank == Poker.Foundation.Rank.Ace ? 1 : (int)value.Rank, suit));
    }

    private void ScheduleBoardCards(int count, bool animate)
    {
        int first = board;
        while (board < count)
            StartCoroutine(DealBoardCard(board++, first, animate));
    }

    private IEnumerator RevealLockedRunout(HoldemSeatPacket[] seats, float spacing)
    {
        yield return new WaitForSecondsRealtime(RunoutHandLeadIn);
        for (int i = 0; i < seats.Length; i++)
        {
            if (i != 0) yield return new WaitForSecondsRealtime(spacing);
            var seat = seats[i];
            grips[seat.seat - 1]?.Reveal(seat.visibleCards[0], seat.visibleCards[1]);
            shownRunoutSeats |= 1 << seat.seat;
            tableAudio.CardFlip();
        }
    }

    private IEnumerator DealBoardCard(int index, int groupStart, bool animate)
    {
        if (animate)
        {
            int ticket = chips.RequestedSweep;
            pendingBoard++;
            while (AccusationPlaying || chips.WaitingForCheck || Time.unscaledTime < runoutBoardAfter) yield return null;
            // Each new authoritative group gets a reading beat, even if an all-in
            // delivers several streets before the previous group has landed.
            if (groupStart > 0)
                while (boardCards[groupStart - 1] == null || Time.time < boardLandedAt[groupStart - 1] + ReadBoardBetweenStreets)
                    yield return null;
            if (chips.FinishedSweep < ticket)
            {
                waitingForSweep++;
                while (chips.FinishedSweep < ticket) yield return null;
                waitingForSweep--;
            }
            float delay = (index - groupStart) * (lockedRunout ? .52f : .11f);
            if (delay > 0f) yield return new WaitForSeconds(delay);
        }
        var card = Instantiate(cardPrefab, tabletop);
        var front = card.transform.Find("Front").GetComponent<MeshRenderer>();
        front.sharedMaterial = boardFaceMaterial;
        front.enabled = false;
        cards.Add(card);

        var pose = card.transform;
        Quaternion boardFacing = Quaternion.Euler(0f, SeatEye.eulerAngles.y, 0f);
        // Rest the near edge on the felt and raise the far edge towards this seat.
        Quaternion shown = boardFacing * Quaternion.Euler(-BoardTilt, 0, 0);
        Vector3 end = boardFacing * new Vector3((index - 2) * BoardSpacing, .004f + BoardEdgeRise, BoardZ);
        pose.localScale = Vector3.one * BoardScale;
        if (animate)
        {
            tableAudio.CardSlide();
            Vector3 start = tabletop.InverseTransformPoint(DealOrigin);
            Vector3 faceDown = end - Vector3.up * BoardEdgeRise;
            pose.localPosition = start;
            pose.localRotation = boardFacing * Quaternion.Euler(0f, 0f, 179.9f);

            var motion = AddDealMotion(card, start, faceDown);
            motion.Initialization();
            motion.PlayFeedbacks();

            bool lastRunoutCard = lockedRunout && index == boardCards.Length - 1;
            float backHold = !lockedRunout ? BoardBackHold : lastRunoutCard ? 1.03f : .42f;
            yield return new WaitForSeconds(BoardSlideDuration + backHold);
            while (state.game.board.Length <= index) yield return null;
            if (lastRunoutCard)
                while (boardCards[index - 1] == null || Time.time < boardLandedAt[index - 1] + .94f)
                    yield return null;
        }
        SetCardValue(card, state.game.board[index]);
        front.enabled = true;
        if (animate)
        {
            tableAudio.CardFlip();
            var back = pose.localRotation;
            var from = pose.localPosition;
            for (float t = 0; t < 1; t += Time.deltaTime / BoardFlipDuration)
            {
                float turn = Mathf.SmoothStep(0, 1, t);
                pose.localPosition = Vector3.Lerp(from, end, turn) + Vector3.up * (.08f * Mathf.Sin(Mathf.PI * turn));
                pose.localRotation = Quaternion.Slerp(back, shown, turn);
                yield return null;
            }
        }
        pose.SetLocalPositionAndRotation(end, shown);
        boardCards[index] = card;
        if (index == 4 && animate && lockedRunout) tableAudio.RiverImpact();
        boardLandedAt[index] = Time.time;
        if (animate) pendingBoard--;
        UpdateRequestMarker(index);
    }

    private static MMF_Player AddDealMotion(CardVisual card, Vector3 start, Vector3 end)
    {
        var motion = card.gameObject.AddComponent<MMF_Player>();
        motion.AddFeedback(new MMF_Position
        {
            AnimatePositionTarget = card.gameObject, Space = MMF_Position.Spaces.Local,
            Mode = MMF_Position.Modes.AtoB, RelativePosition = false, InitialPosition = start,
            DestinationPosition = end, AnimatePositionDuration = BoardSlideDuration,
            AnimatePositionTween = new MMTweenType(AnimationCurve.EaseInOut(0, 0, 1, 1))
        });
        return motion;
    }

    private void RefreshRequestMarkers()
    {
        for (int i = 0; i < boardCards.Length; i++) UpdateRequestMarker(i);
    }

    private void UpdateRequestMarker(int index)
    {
        if (boardCards[index] == null || requestMarkerMaterial == null) return;
        bool selected = HoldemDealerSelectionPacketReader.FindOwnAppliedCard(state, index) != null;
        if (selected && requestMarkers[index] == null)
        {
            var marker = new GameObject("Own Request Card Outline");
            marker.transform.SetParent(boardCards[index].transform, false);
            marker.transform.SetLocalPositionAndRotation(new Vector3(0f, .003f, 0f),
                Quaternion.Euler(90f, 0f, 0f));
            var line = marker.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.alignment = LineAlignment.TransformZ;
            line.loop = true;
            line.positionCount = 4;
            line.SetPositions(new[] { new Vector3(-.045f, -.063f, 0f), new Vector3(-.045f, .063f, 0f),
                new Vector3(.045f, .063f, 0f), new Vector3(.045f, -.063f, 0f) });
            line.startWidth = line.endWidth = .0045f;
            line.sharedMaterial = requestMarkerMaterial;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            requestMarkers[index] = line;
        }
        if (requestMarkers[index] != null) requestMarkers[index].gameObject.SetActive(selected);
    }

    private void SetFirstPersonChair(MeshRenderer chair)
    {
        if (firstPersonChair == chair) return;
        if (firstPersonChair != null) firstPersonChair.shadowCastingMode = chairShadows;
        firstPersonChair = chair;
        if (chair == null) return;
        chairShadows = chair.shadowCastingMode;
        chair.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
    }

    private void OnDestroy()
    {
        if (session != null) session.EmoteReceived -= PlayEmote;
        emotes?.Dispose();
        rabbitCards?.Dispose();
        SetFirstPersonChair(null);
        reactions?.Release();
    }

    private void ClearCards()
    {
        showdownCards.Clear();
        rabbitCards.Reset();
        StopAllCoroutines();
        foreach (var card in cards) Destroy(card.gameObject);
        cards.Clear();
        Array.Clear(boardCards, 0, boardCards.Length);
        Array.Clear(requestMarkers, 0, requestMarkers.Length);
        for (int i = 0; i < grips.Length; i++)
        {
            grips[i]?.Release();
            grips[i] = null;
        }
        dealtSeats.Clear();
        board = pendingBoard = waitingForSweep = 0;
        lockedRunout = false;
        showdownSeats = Array.Empty<int>();
        showdownZoom = 0f;
        showdownStarted = -1f;
        shownRunoutSeats = 0;
        runoutBoardAfter = 0f;
        animationUntil = 0f;
    }

}
