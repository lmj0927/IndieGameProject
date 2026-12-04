using System.Linq;
using Poker.Application;
using Poker.Foundation;
using UnityEngine;
using UnityEngine.Rendering;

internal sealed class Play2TableAtmosphere : MonoBehaviour
{
    private const string RoomKey = "Play2.DarkRoom";
    internal static bool DarkRoom => PlayerPrefs.GetInt(RoomKey, 0) == 1;
    private Renderer[] surroundings;
    private bool[] surroundingsVisible;
    private GameObject room, felt;
    private Light[] tableLights;
    private MaterialPropertyBlock properties;
    private SkinnedMeshRenderer[][] actors;
    private Color[][] originalColors;
    private Light[] directions;
    private float[] intensities;
    private Color[] lightColors;
    private AmbientMode ambientMode;
    private Color ambientColor;
    private float ambientIntensity, reflectionIntensity;
    private bool initialized;
    private readonly float[] shade = { 1, 1, 1, 1 };
    private readonly float[] targetShade = { 1, 1, 1, 1 };
    private Light[] seatLights;
    private Light accusationFill;
    private Vector3 accusationLightCenter;
    private Quaternion[] seatLightAngles;
    private int accusationAccuser, accusationTarget;
    private readonly float[] seatIntensity = new float[4];
    private float stageDim, targetDim;
    private bool indoor;
    internal bool IsIndoor => indoor;

    internal void Initialize(Transform table, GameObject[] players, Transform[] eyes)
    {
        properties = new MaterialPropertyBlock();
        actors = players.Select(player => player.GetComponentsInChildren<SkinnedMeshRenderer>(true)).ToArray();
        originalColors = actors.Select(skins => skins.Select(skin => skin.sharedMaterial.GetColor("_BaseColor")).ToArray()).ToArray();
        directions = FindObjectsByType<Light>(FindObjectsSortMode.None).Where(light => light.type == LightType.Directional).ToArray();
        intensities = directions.Select(light => light.intensity).ToArray();
        lightColors = directions.Select(light => light.color).ToArray();
        ambientMode = RenderSettings.ambientMode;
        ambientColor = RenderSettings.ambientLight;
        ambientIntensity = RenderSettings.ambientIntensity;
        reflectionIntensity = RenderSettings.reflectionIntensity;
        string[] environmentRoots = { "Terrain", "Buildings", "Sky", "Rocks", "Path", "Vegetation", "Props", "Exterior" };
        surroundings = FindObjectsByType<Renderer>(FindObjectsSortMode.None)
            .Where(renderer => environmentRoots.Contains(renderer.transform.root.name)
                && renderer.name != "table" && !renderer.name.StartsWith("Table Chair ", System.StringComparison.Ordinal)).ToArray();
        surroundingsVisible = surroundings.Select(renderer => renderer.enabled).ToArray();
        room = Instantiate(Resources.Load<GameObject>("TablePresentation/QuietRoom"), table.position, Quaternion.identity, transform);
        var key = AddLight("Table overhead", table.position + Vector3.up * 2.01f, LightType.Spot, 3.6f, 6);
        key.transform.rotation = Quaternion.Euler(90, 0, 0);
        key.spotAngle = 82;
        key.innerSpotAngle = 60;
        key.shadows = LightShadows.Soft;
        var fill = AddLight("Table face fill", table.position + Vector3.up * .70f, LightType.Point, .55f, 3.5f);
        tableLights = new[] { key, fill };
        seatLights = new Light[players.Length];
        seatLightAngles = new Quaternion[players.Length];
        accusationLightCenter = table.position;
        accusationFill = AddLight("Accusation soft fill", table.position, LightType.Point, 1.15f, 2.65f);
        accusationFill.color = Play2UGui.Hex("E8D9D1");
        accusationFill.enabled = false;
        for (int i = 0; i < seatLights.Length; i++)
        {
            Vector3 inward = Vector3.ProjectOnPlane(table.position - eyes[i].position, Vector3.up).normalized;
            var light = AddLight("Seat " + (i + 1) + " light",
                eyes[i].position + inward * .48f + Vector3.up * .82f, LightType.Spot, 0, 3);
            light.transform.LookAt(eyes[i].position + inward * .11f - Vector3.up * .38f);
            light.spotAngle = 48;
            light.innerSpotAngle = 28;
            seatLights[i] = light;
            seatLightAngles[i] = light.transform.rotation;
        }

        felt = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        felt.name = "Table felt";
        Destroy(felt.GetComponent<Collider>());
        felt.transform.SetParent(table, false);
        felt.transform.localPosition = Vector3.up * .002f;
        felt.transform.localScale = new Vector3(1.17f, .001f, 1.17f);
        felt.GetComponent<Renderer>().sharedMaterial = Resources.Load<Material>("TablePresentation/Felt");
        initialized = true;
        ApplyRoomMode();
    }

    internal static void SelectRoom(bool indoor)
    {
        PlayerPrefs.SetInt(RoomKey, indoor ? 1 : 0);
        FindFirstObjectByType<Play2TableAtmosphere>()?.ApplyRoomMode();
    }

    private void ApplyRoomMode()
    {
        indoor = DarkRoom;
        room.SetActive(indoor);
        felt.SetActive(indoor);
        for (int i = 0; i < surroundings.Length; i++)
            surroundings[i].enabled = !indoor && surroundingsVisible[i];
        foreach (var light in tableLights) light.enabled = indoor;
        RenderSettings.ambientMode = indoor ? AmbientMode.Flat : ambientMode;
        RenderSettings.ambientLight = indoor ? new Color(.15f, .17f, .21f) : ambientColor;
        RenderSettings.ambientIntensity = indoor ? .6f : ambientIntensity;
        RenderSettings.reflectionIntensity = indoor ? .18f : reflectionIntensity;
        for (int i = 0; i < directions.Length; i++)
        {
            directions[i].intensity = indoor ? .05f : intensities[i];
            directions[i].color = indoor ? new Color(.56f, .65f, .85f) : lightColors[i];
        }
    }

    private Light AddLight(string label, Vector3 position, LightType type, float intensity, float range)
    {
        var item = new GameObject(label);
        item.transform.SetParent(transform, false);
        item.transform.position = position;
        var light = item.AddComponent<Light>();
        light.type = type;
        light.intensity = intensity;
        light.range = range;
        light.color = new Color(1, .88f, .69f);
        return light;
    }

    internal void Present(HoldemRoomPacket packet, Play2TablePreview.ShowdownBeat beat, int revealingSeat, int[] highlighted)
    {
        var game = packet?.game;
        bool reveal = beat == Play2TablePreview.ShowdownBeat.Reveal;
        bool award = beat == Play2TablePreview.ShowdownBeat.Award || beat == Play2TablePreview.ShowdownBeat.Finished;
        targetDim = reveal ? .72f : award ? 1f : 0f;
        int remaining = game?.seats.Count(seat => seat.dealtIn &&
            seat.status != (int)HoldemSeatStatus.Folded && seat.status != (int)HoldemSeatStatus.Busted) ?? 0;
        for (int i = 0; i < targetShade.Length; i++)
        {
            var seat = game?.seats.FirstOrDefault(value => value.seat == i + 1);
            bool folded = seat?.status == (int)HoldemSeatStatus.Folded;
            bool outOfGame = seat?.status == (int)HoldemSeatStatus.Busted;
            targetShade[i] = outOfGame ? .40f : folded ? .60f : 1f;
            bool livePair = remaining == 2 && seat?.dealtIn == true && !folded && !outOfGame && game?.hasResult == false;
            bool openingHand = i + 1 == revealingSeat;
            bool focus = beat == Play2TablePreview.ShowdownBeat.Finished || System.Array.IndexOf(highlighted, i + 1) >= 0;
            seatIntensity[i] = award && seat?.awarded > 0 ? (focus ? 1.05f : .70f) : reveal && openingHand ? .95f : livePair ? .75f : 0f;
        }
    }

    internal void AccusationStage(bool stage, int accuser, int target, Transform[] heads)
    {
        bool wasOnStage = accusationAccuser > 0;
        accusationAccuser = stage ? accuser : 0;
        accusationTarget = stage ? target : 0;
        if (!stage)
        {
            if (wasOnStage)
            {
                accusationFill.enabled = false;
                ApplyRoomMode();
                for (int i = 0; i < seatLights.Length; i++) seatLights[i].transform.rotation = seatLightAngles[i];
            }
            return;
        }
        if (!wasOnStage)
        {
            room.SetActive(true);
            felt.SetActive(true);
            foreach (var renderer in surroundings)
                if (renderer != null) renderer.enabled = false;
            foreach (var light in tableLights) light.enabled = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Play2UGui.Hex("242333");
            RenderSettings.ambientIntensity = .32f;
            RenderSettings.reflectionIntensity = .1f;
        }
        var face = heads[(target > 0 ? target : accuser) - 1].position;
        Vector3 towardCenter = Vector3.ProjectOnPlane(accusationLightCenter - face, Vector3.up).normalized;
        accusationFill.transform.position = face + towardCenter * .84f + Vector3.up * .21f;
        accusationFill.enabled = true;
        seatLights[accuser - 1].transform.LookAt(heads[accuser - 1].position);
        if (target > 0) seatLights[target - 1].transform.LookAt(face);
    }

    internal void LightPortrait(int winner)
    {
        targetDim = .30f;
        for (int i = 0; i < targetShade.Length; i++)
        {
            targetShade[i] = 1f;
            seatIntensity[i] = i + 1 == winner ? 1.05f : .42f;
        }
    }

    private void LateUpdate()
    {
        if (!initialized) return;
        stageDim = Mathf.MoveTowards(stageDim, targetDim, Time.deltaTime * 2.2f);
        bool accusation = accusationAccuser > 0;
        for (int i = 0; i < directions.Length; i++)
            directions[i].intensity = accusation ? .025f
                : (indoor ? .05f : intensities[i]) * Mathf.Lerp(1f, .48f, stageDim);
        if (indoor) tableLights[0].intensity = Mathf.Lerp(3.6f, 2.45f, stageDim);
        for (int i = 0; i < actors.Length; i++)
        {
            bool atSpotlight = i + 1 == accusationAccuser || i + 1 == accusationTarget;
            float shadeTarget = accusation ? (atSpotlight ? 1f : .45f) : targetShade[i];
            shade[i] = Mathf.MoveTowards(shade[i], shadeTarget, Time.deltaTime * (accusation ? 3f : .8f));
            for (int mesh = 0; mesh < actors[i].Length; mesh++)
            {
                var skin = actors[i][mesh];
                skin.GetPropertyBlock(properties);
                properties.SetColor("_BaseColor", originalColors[i][mesh] * new Color(shade[i], shade[i], shade[i], 1));
                skin.SetPropertyBlock(properties);
            }
            var light = seatLights[i];
            float wantedLight = accusation ? (atSpotlight ? 3.25f : 0f) : seatIntensity[i];
            light.intensity = Mathf.MoveTowards(light.intensity, wantedLight, Time.deltaTime * 15f);
            light.enabled = light.intensity > .015f && (accusation || indoor || stageDim > .015f);
        }
    }

    private void OnDestroy()
    {
        if (!initialized) return;
        RenderSettings.ambientMode = ambientMode;
        RenderSettings.ambientLight = ambientColor;
        RenderSettings.ambientIntensity = ambientIntensity;
        RenderSettings.reflectionIntensity = reflectionIntensity;
        for (int i = 0; i < directions.Length; i++)
        {
            if (directions[i] == null) continue;
            directions[i].intensity = intensities[i];
            directions[i].color = lightColors[i];
        }
    }
}
