using System;
using System.Linq;
using Poker.Application;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The room commits the verdict immediately. Hold the previous presentation until the reveal.
internal sealed class Play2AccusationScene
{
    internal const float CutAt = 2.65f, StageAt = 4.40f, RevealAt = 9.60f, Duration = 13.20f;
    internal const float StageTransitionAt = StageAt - .28f;
    private static readonly Color Cream = Play2UGui.Hex("FFF0D1");
    private static readonly Color Amber = Play2UGui.Hex("F0CA83");
    private static readonly Color Red = Play2UGui.Hex("AA302F");
    private static readonly Color Ink = Play2UGui.Hex("130F13");
    private static readonly Color Mist = Play2UGui.Hex("D5EAF4");
    private readonly RectTransform overlay, impact, verdict;
    private readonly CanvasGroup letterbox, impactFade, verdictFade;
    private readonly Image shade, verdictRule;
    private readonly TextMeshProUGUI pairing, question, judgment, detail;
    private readonly Play2AccusationInk verdictInk;
    private readonly RawImage accuserFace, targetFace;
    private readonly Image[] beats = new Image[3];
    private bool styledResult, playedImpact;
    private HoldemRoomPacket confirmed;
    private HoldemTurnAccusationPacket shownVerdict;
    private float started;

    internal bool Playing => confirmed != null;
    internal float Age => Time.unscaledTime - started;
    internal float FinishAt => started + Duration;
    internal int Accuser => confirmed?.turnAccusation.accuser ?? 0;
    internal int RevealedTarget => ResultVisible && shownVerdict.caught ? shownVerdict.target : 0;
    internal bool IsStage => Playing && Age >= StageTransitionAt;
    internal bool ResultVisible => Playing && Age >= RevealAt;

    internal Play2AccusationScene(RectTransform canvas, TMP_FontAsset font)
    {
        overlay = Play2UGui.Fill("Accusation cinematic", canvas);
        shade = Play2UGui.Image(overlay, Color.clear, true);
        letterbox = Play2UGui.Fill("Stage curtains", overlay).gameObject.AddComponent<CanvasGroup>();
        MakeBar((RectTransform)letterbox.transform, true);
        MakeBar((RectTransform)letterbox.transform, false);

        var illustration = Play2UGui.Fill("Accusation impact layer", overlay);
        impactFade = illustration.gameObject.AddComponent<CanvasGroup>();
        var rays = Play2UGui.Fill("Comic impact rays", illustration).gameObject.AddComponent<Play2AccusationInk>();
        rays.Configure(Play2AccusationInk.Shape.Rays, Play2UGui.Hex("EFAC6C"));

        impact = Play2UGui.Rect("Accusation stamp", illustration, Vector2.zero, new Vector2(525, 154));
        impact.anchorMin = impact.anchorMax = new Vector2(.5f, .74f);
        impact.localEulerAngles = new Vector3(0, 0, -7f);
        CutPaper("Stamp offset", impact, new Vector2(6, -8), new Vector2(539, 163), Ink);
        CutPaper("Stamp gold edge", impact, Vector2.zero, new Vector2(535, 155), Amber);
        CutPaper("Stamp lacquer", impact, Vector2.zero, new Vector2(523, 143), Red);
        CutPaper("Stamp shadow", impact, new Vector2(0, -51), new Vector2(467, 25), Play2UGui.Hex("82242A"));
        var callShadow = Play2UGui.Text("Lettering shadow", impact, "고발!", new Vector2(4, -5), new Vector2(438, 124),
            116, Play2UGui.Hex("671C1C"), font, style: FontStyles.Bold | FontStyles.Italic);
        var call = Play2UGui.Text("고발!", impact, "고발!", new Vector2(0, 0), callShadow.rectTransform.sizeDelta,
            116, Cream, font, style: FontStyles.Bold | FontStyles.Italic);
        call.characterSpacing = callShadow.characterSpacing = 5;
        Diamond("Left diamond", impact, new Vector2(-216, 0), 20, Amber);
        Diamond("Right diamond", impact, new Vector2(216, 0), 20, Amber);

        verdict = Play2UGui.Rect("Verdict plaque", overlay, Vector2.zero, new Vector2(586, 180));
        verdict.anchorMin = verdict.anchorMax = new Vector2(.5f, .20f);
        verdictFade = verdict.gameObject.AddComponent<CanvasGroup>();
        CutPaper("Plaque shadow", verdict, new Vector2(0, -8), new Vector2(590, 183), Play2UGui.Hex("080A0DDA"));
        verdictInk = CutPaper("Plaque border", verdict, Vector2.zero, new Vector2(586, 180), Amber);
        CutPaper("Plaque fill", verdict, Vector2.zero, new Vector2(581, 175), Play2UGui.Hex("171518FA"));
        CutPaper("Plaque upper inset", verdict, new Vector2(0, 62), new Vector2(564, 39), Play2UGui.Hex("211D21"));
        verdictRule = Play2UGui.Panel("Engraved rule", verdict, new Vector2(0, 40), new Vector2(510, 1.5f), Amber)
            .GetComponent<Image>();
        Diamond("Left plate corner", verdict, new Vector2(-259, 40), 7, Amber);
        Diamond("Right plate corner", verdict, new Vector2(259, 40), 7, Amber);
        accuserFace = MakeFace(verdict, -236);
        targetFace = MakeFace(verdict, 236);
        pairing = Play2UGui.Text("Accuser and respondent", verdict, "", new Vector2(0, 62), new Vector2(414, 30), 24,
            Cream, font, style: FontStyles.Bold);
        question = Play2UGui.Text("Verdict suspense", verdict, "과연 고발이 맞았을까?", new Vector2(0, -5), new Vector2(537, 65), 43,
            Cream, font, style: FontStyles.Bold);
        judgment = Play2UGui.Text("Verdict headline", verdict, "", new Vector2(0, -5), new Vector2(537, 74), 65,
            Amber, font, style: FontStyles.Bold);
        detail = Play2UGui.Text("Verdict consequence", verdict, "", new Vector2(0, -60), new Vector2(528, 34), 23, Cream, font);
        pairing.richText = detail.richText = false;
        pairing.textWrappingMode = detail.textWrappingMode = TextWrappingModes.NoWrap;
        Play2HudArt.Fit(pairing, 16);
        Play2HudArt.Fit(detail, 16);
        for (int i = 0; i < beats.Length; i++)
            beats[i] = Diamond("Deliberation", verdict, new Vector2((i - 1) * 26, -58), 10, Amber);
        overlay.gameObject.SetActive(false);
    }

    private static Play2AccusationInk CutPaper(string name, RectTransform parent, Vector2 position, Vector2 size, Color tone)
    {
        var paper = Play2UGui.Rect(name, parent, position, size).gameObject.AddComponent<Play2AccusationInk>();
        paper.Configure(Play2AccusationInk.Shape.Paper, tone);
        return paper;
    }

    private static Image Diamond(string name, RectTransform parent, Vector2 position, float size, Color color)
    {
        var rect = Play2UGui.Panel(name, parent, position, Vector2.one * size, color);
        rect.localEulerAngles = new Vector3(0, 0, 45f);
        return rect.GetComponent<Image>();
    }

    private static void MakeBar(RectTransform parent, bool top)
    {
        var bar = Play2UGui.Panel(top ? "Top bar" : "Bottom bar", parent, Vector2.zero, Vector2.zero, Ink);
        bar.anchorMin = top ? Vector2.up : Vector2.zero;
        bar.anchorMax = top ? Vector2.one : Vector2.right;
        bar.offsetMin = top ? new Vector2(0, -62) : Vector2.zero;
        bar.offsetMax = top ? Vector2.zero : new Vector2(0, 62);
    }

    private static RawImage MakeFace(RectTransform parent, float x)
    {
        var face = Play2UGui.Rect("Seat portrait", parent, new Vector2(x, 62), new Vector2(36, 36))
            .gameObject.AddComponent<RawImage>();
        face.raycastTarget = false;
        return face;
    }

    internal bool Shows(HoldemTurnAccusationPacket verdict) => SameVerdict(shownVerdict, verdict);

    internal HoldemRoomPacket Present(HoldemRoomPacket current, HoldemRoomPacket incoming, Action<int> onCall, Action onImpact)
    {
        bool sameHand = current?.hasGame == true && incoming?.hasGame == true
            && current.sessionId == incoming.sessionId && current.viewerSeat == incoming.viewerSeat
            && current.game.handId == incoming.game.handId;
        if (!sameHand)
        {
            Clear();
            shownVerdict = null;
            return incoming;
        }
        if (Playing && Age >= Duration) Clear();
        var verdict = incoming.hasTurnAccusation ? incoming.turnAccusation : null;
        if (!Playing && !incoming.paused && verdict != null && verdict.handId == current.game.handId && !Shows(verdict)
            && !SameVerdict(current.hasTurnAccusation ? current.turnAccusation : null, verdict))
        {
            confirmed = incoming;
            shownVerdict = verdict;
            started = Time.unscaledTime;
            styledResult = false;
            playedImpact = false;
            Play2HudArt.SetSeatPortrait(accuserFace, verdict.accuser);
            targetFace.gameObject.SetActive(false);
            pairing.text = $"{Name(incoming, verdict.accuser)}의 고발";
            int folded = verdict.caught ? verdict.target : verdict.accuser;
            string outcome = $"{Name(incoming, folded)} 폴드";
            var fine = incoming.history?.entries?.LastOrDefault(entry => entry.kind == (int)HoldemHistoryKind.AccusationFine
                && entry.seat == folded && entry.street == verdict.street);
            if (!verdict.caught && fine?.amount > 0) outcome += $"   벌금 {fine.amount}칩";
            detail.text = outcome;
            overlay.gameObject.SetActive(true);
            overlay.SetAsLastSibling();
            onCall(verdict.accuser);
        }
        if (!Playing) return incoming;
        if (!playedImpact && Age >= CutAt)
        {
            playedImpact = true;
            if (Age < StageAt) onImpact();
        }
        Draw();
        return ResultVisible ? confirmed : current;
    }

    private void Draw()
    {
        float age = Age;
        bool cut = age >= CutAt && age < StageAt;
        bool result = ResultVisible;
        float outro = Mathf.Clamp01((Duration - age) / .45f);
        letterbox.alpha = Mathf.Min(Mathf.Clamp01(age / .25f), outro);
        shade.color = new Color(.045f, .012f, .024f, cut ? .23f : .13f * letterbox.alpha);

        impactFade.gameObject.SetActive(cut);
        if (cut)
        {
            float strike = Mathf.Clamp01((age - CutAt) / .28f);
            float settle = Mathf.SmoothStep(0, 1, strike);
            impact.localScale = Vector3.one * Mathf.Lerp(1.39f, 1f, settle);
            impact.anchoredPosition = new Vector2(Mathf.Lerp(-140f, 0f, settle), Mathf.Lerp(-22f, 0f, settle));
            impactFade.alpha = Mathf.Min(Mathf.Clamp01((age - CutAt) / .075f),
                Mathf.Clamp01((StageTransitionAt - age) / .32f));
        }

        verdict.gameObject.SetActive(age >= StageAt);
        if (age < StageAt) return;
        float rise = Mathf.SmoothStep(0f, 1f, (age - StageAt) / .45f);
        verdict.anchoredPosition = new Vector2(0, -24 * (1f - rise));
        verdictFade.alpha = rise * outro;

        if (styledResult != result || age - StageAt <= .08f)
        {
            Color trim = result && !shownVerdict.caught ? Mist : Amber;
            verdictInk.color = trim;
            verdictRule.color = trim;
            judgment.color = trim;
            judgment.text = shownVerdict.caught ? "고발 적중" : "고발 실패";
            if (RevealedTarget > 0)
            {
                Play2HudArt.SetSeatPortrait(targetFace, RevealedTarget);
                targetFace.gameObject.SetActive(true);
                pairing.text = $"{Name(confirmed, Accuser)}  →  {Name(confirmed, RevealedTarget)}";
            }
            styledResult = result;
        }

        question.gameObject.SetActive(!result);
        judgment.gameObject.SetActive(result);
        detail.gameObject.SetActive(result);
        if (result)
        {
            float stamp = Mathf.SmoothStep(0f, 1f, (age - RevealAt) / .24f);
            judgment.rectTransform.localScale = Vector3.one * Mathf.Lerp(1.15f, 1f, stamp);
        }
        for (int i = 0; i < beats.Length; i++)
        {
            var beat = beats[i];
            beat.gameObject.SetActive(!result);
            if (result) continue;

            float beatAt = StageAt + .75f + i * 1.36f;
            float light = Mathf.SmoothStep(0f, 1f, (age - beatAt) / .30f);
            beat.color = Color.Lerp(Play2UGui.Hex("54464C"), Amber, light);
            float pulse = 1f + .30f * Mathf.Sin(Mathf.Clamp01((age - beatAt) / .32f) * Mathf.PI);
            beat.rectTransform.localScale = new Vector3(pulse, pulse, 1f);
        }
    }

    private void Clear()
    {
        confirmed = null;
        overlay.gameObject.SetActive(false);
    }

    private static bool SameVerdict(HoldemTurnAccusationPacket a, HoldemTurnAccusationPacket b) =>
        a != null && b != null && a.handId == b.handId && a.street == b.street && a.accuser == b.accuser
        && a.caught == b.caught && (!a.caught || a.target == b.target);

    private static string Name(HoldemRoomPacket packet, int seat) =>
        packet.members.FirstOrDefault(member => member.seat == seat)?.name ?? $"{seat}번";
}

[AddComponentMenu("")]
[RequireComponent(typeof(CanvasRenderer))]
internal sealed class Play2AccusationInk : MaskableGraphic
{
    internal enum Shape { Paper, Rays }

    private static readonly Vector2[] PaperCorners =
    {
        new(-1f, -.64f), new(-.89f, -1f), new(.87f, -1f), new(1f, -.59f),
        new(1f, .58f), new(.88f, 1f), new(-.88f, 1f), new(-1f, .60f)
    };

    private Shape shape;

    internal void Configure(Shape value, Color tint)
    {
        shape = value;
        color = tint;
        raycastTarget = false;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Vector2 half = rectTransform.rect.size / 2f;
        if (shape == Shape.Paper)
        {
            mesh.AddVert(Vector2.zero, color, Vector2.zero);
            foreach (Vector2 corner in PaperCorners)
                mesh.AddVert(Vector2.Scale(corner, half), color, Vector2.zero);
            for (int i = 0; i < PaperCorners.Length; i++)
                mesh.AddTriangle(0, i + 1, (i + 1) % PaperCorners.Length + 1);
            return;
        }

        Vector2 vanishing = new(0, half.y * .44f);
        for (int i = 0; i < 30; i++)
        {
            float angle = (i * 12f + (i % 3) * 3f) * Mathf.Deg2Rad;
            Vector2 axis = new(Mathf.Cos(angle), Mathf.Sin(angle));
            Vector2 across = new(-axis.y, axis.x);
            float length = Mathf.Lerp(.55f, .83f, (i * 7 % 13) / 12f);
            Vector2 outer = vanishing + Vector2.Scale(axis, half * 2.15f);
            Vector2 inner = vanishing + Vector2.Scale(axis, half * length);
            float width = 2f + (i * 5 % 7);
            Color soft = new(color.r, color.g, color.b, i % 4 == 0 ? .88f : .40f);
            int index = mesh.currentVertCount;
            mesh.AddVert(outer - across * width, soft, Vector2.zero);
            mesh.AddVert(inner, soft, Vector2.zero);
            mesh.AddVert(outer + across * width, soft, Vector2.zero);
            mesh.AddTriangle(index, index + 1, index + 2);
        }
    }
}
