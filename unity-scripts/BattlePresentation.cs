using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.EventSystems;

// Battle camera + HUD: duelist plates (HP with damage trail, element cooldowns, rival attunement),
// element cycle legend, incoming-attack warning, banners, floating combat text, hit vignette and camera shake.
public class BattlePresentation : MonoBehaviour {
    // Tone: dark slate glass panels, warm ivory type, element colours as the only saturated accents.
    public static readonly Color PanelColor = new Color(.045f, .06f, .085f, .78f);
    public static readonly Color Ink = new Color(.96f, .93f, .86f);
    public static readonly Color InkDim = new Color(.66f, .69f, .74f);
    public static readonly Color PlayerColor = new Color(.37f, .86f, .7f);
    public static readonly Color EnemyColor = new Color(.93f, .38f, .3f);
    public static readonly Color Gold = new Color(1f, .8f, .35f);   // guard break: the reward for defending

    public WebcamPreview Preview { get; private set; }

    Camera cam; Vector3 camPos; Quaternion camRot;
    RectTransform canvasRect;
    Bar playerBar, enemyBar;
    TMP_Text playerHp, enemyHp, attuneName, attuneHint, incomingTitle, incomingElement, incomingHint, bannerTitle, bannerSub;
    Image attuneDot, vignette;
    CanvasGroup incoming, banner;
    readonly Chip[] chips = new Chip[4];
    Image wallPill, guardPill, guardFill; TMP_Text wallLabel, guardLabel;
    float shake, vignetteAlpha, bannerUntil, bannerStart, incomingTarget;
    Color vignetteColor = Color.red;
    readonly List<PopupItem> popups = new List<PopupItem>();

    class Bar { public Image fill, trail; public float value = 1, trailValue = 1, trailWait; public Color color; }
    class Chip { public Image ring, fill; public TMP_Text letter; public float lastReady = 1; public float pulse; }
    class PopupItem { public RectTransform rect; public TMP_Text text; public Vector3 world; public float born, life; public bool big; }

    public void Build(Camera camera, Transform arena) {
        cam = camera;
        // Rear-left player, front-right opponent; fixed diagonal 3D battle view, relative to the arena origin.
        cam.transform.SetParent(null, true);
        cam.transform.position = arena.TransformPoint(new Vector3(-1.6892796f, 1.7757857f, -1.1559143f));
        cam.transform.rotation = arena.rotation * new Quaternion(.030648912f, .21299562f, -.006684841f, .9765495f);
        cam.transform.localScale = Vector3.one;
        cam.orthographic = false;
        cam.rect = new Rect(0, 0, 1, 1);
        camPos = cam.transform.position; camRot = cam.transform.rotation;

        var canvasGo = new GameObject("BattleHUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGo.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720); scaler.matchWidthOrHeight = .5f;
        canvasRect = canvasGo.GetComponent<RectTransform>();

        vignette = Panel(canvasGo.transform, "HitVignette", new Vector2(.5f, .5f), Vector2.zero, Vector2.zero, new Color(1, 0, 0, 0));
        Stretch(vignette.rectTransform); vignette.sprite = ElementalFx.Vignette; vignette.raycastTarget = false;

        BuildPlayerPlate(canvasGo.transform);
        BuildEnemyPlate(canvasGo.transform);
        BuildLegend(canvasGo.transform);
        BuildIncoming(canvasGo.transform);
        BuildBanner(canvasGo.transform);

        if (!FindAnyObjectByType<EventSystem>()) {
            var events = new GameObject("BattleEvents", typeof(EventSystem));
            #if ENABLE_INPUT_SYSTEM
            events.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            #else
            events.AddComponent<StandaloneInputModule>();
            #endif
        }
        Preview = gameObject.AddComponent<WebcamPreview>(); Preview.Build(canvasGo.transform);
    }

    // ---------- plates ----------
    void BuildPlayerPlate(Transform root) {
        var plate = Plate(root, "PlayerPlate", new Vector2(0, 1), new Vector2(24, -20), new Vector2(392, 122), PlayerColor);
        Text(plate, "Name", new Vector2(0, 1), new Vector2(22, -12), new Vector2(200, 24), 15, "나", InkDim, FontStyles.Bold, 6);
        playerHp = Text(plate, "HP", new Vector2(1, 1), new Vector2(-18, -8), new Vector2(160, 30), 26, "100", Ink, FontStyles.Bold);
        playerHp.alignment = TextAlignmentOptions.Right;
        playerBar = MakeBar(plate, new Vector2(0, 1), new Vector2(22, -44), new Vector2(352, 12), PlayerColor, false);
        string[] letters = { "불", "물", "땅", "풍" };
        for (int i = 0; i < 4; i++) {
            string el = ElementRules.All[i];
            var c = new Chip();
            c.ring = Panel(plate, el + "Chip", new Vector2(0, 1), new Vector2(22 + i * 46, -68), new Vector2(38, 38), ElementRules.Color(el) * new Color(1, 1, 1, .35f));
            c.ring.sprite = ElementalFx.Circle;
            var inner = Panel(c.ring.transform, "Inner", new Vector2(.5f, .5f), Vector2.zero, new Vector2(32, 32), new Color(.03f, .04f, .06f, .95f));
            inner.sprite = ElementalFx.Circle;
            c.fill = Panel(c.ring.transform, "Fill", new Vector2(.5f, .5f), Vector2.zero, new Vector2(32, 32), ElementRules.Color(el));
            c.fill.sprite = ElementalFx.Circle; c.fill.type = Image.Type.Filled; c.fill.fillMethod = Image.FillMethod.Radial360;
            c.fill.fillOrigin = (int)Image.Origin360.Top; c.fill.fillClockwise = true;
            c.letter = Text(c.ring.transform, "Letter", new Vector2(.5f, .5f), Vector2.zero, new Vector2(38, 38), 15, letters[i], Ink, FontStyles.Bold);
            c.letter.alignment = TextAlignmentOptions.Center;
            chips[i] = c;
        }
        wallPill = Panel(plate, "WallPill", new Vector2(0, 1), new Vector2(214, -74), new Vector2(160, 26), new Color(1, 1, 1, .08f));
        wallPill.sprite = ElementalFx.Rounded; wallPill.type = Image.Type.Sliced; wallPill.pixelsPerUnitMultiplier = 1.6f;
        wallLabel = Text(wallPill.transform, "Label", new Vector2(.5f, .5f), Vector2.zero, new Vector2(160, 26), 13, "방어벽 준비", InkDim, FontStyles.Bold, 3);
        wallLabel.alignment = TextAlignmentOptions.Center;
    }

    void BuildEnemyPlate(Transform root) {
        var plate = Plate(root, "EnemyPlate", new Vector2(1, 1), new Vector2(-24, -20), new Vector2(392, 122), EnemyColor);
        var name = Text(plate, "Name", new Vector2(1, 1), new Vector2(-22, -12), new Vector2(200, 24), 15, "상대", InkDim, FontStyles.Bold, 6);
        name.alignment = TextAlignmentOptions.Right;
        enemyHp = Text(plate, "HP", new Vector2(0, 1), new Vector2(18, -8), new Vector2(160, 30), 26, "200", Ink, FontStyles.Bold);
        enemyBar = MakeBar(plate, new Vector2(1, 1), new Vector2(-22, -44), new Vector2(352, 12), EnemyColor, true);
        var label = Text(plate, "AttuneLabel", new Vector2(1, 1), new Vector2(-22, -66), new Vector2(120, 18), 11, "현재 속성", InkDim, FontStyles.Bold, 4);
        label.alignment = TextAlignmentOptions.Right;
        attuneDot = Panel(plate, "AttuneDot", new Vector2(1, 1), new Vector2(-150, -88), new Vector2(14, 14), Color.white);
        attuneDot.sprite = ElementalFx.Circle;
        attuneName = Text(plate, "Attune", new Vector2(1, 1), new Vector2(-22, -82), new Vector2(124, 26), 20, "", Ink, FontStyles.Bold, 2);
        attuneName.alignment = TextAlignmentOptions.Right;
        attuneHint = Text(plate, "AttuneHint", new Vector2(0, 1), new Vector2(18, -94), new Vector2(200, 20), 13, "", InkDim, FontStyles.Normal);
        // Guard state: "가드 유지" normally; a draining gold bar while the guard is broken.
        guardPill = Panel(plate, "GuardPill", new Vector2(0, 1), new Vector2(18, -64), new Vector2(172, 24), new Color(1, 1, 1, .08f));
        guardPill.sprite = ElementalFx.Rounded; guardPill.type = Image.Type.Sliced; guardPill.pixelsPerUnitMultiplier = 1.6f;
        guardFill = Panel(guardPill.transform, "Fill", Vector2.zero, Vector2.zero, Vector2.zero, Gold); Stretch(guardFill.rectTransform);
        guardFill.rectTransform.anchorMax = new Vector2(1, 0); guardFill.rectTransform.offsetMin = new Vector2(8, 3); guardFill.rectTransform.offsetMax = new Vector2(-8, 6);
        guardFill.enabled = false;
        guardLabel = Text(guardPill.transform, "Label", new Vector2(.5f, .5f), Vector2.zero, new Vector2(172, 24), 12, "가드 유지", InkDim, FontStyles.Bold, 3);
        guardLabel.alignment = TextAlignmentOptions.Center;
    }

    public void SetGuard(bool broken, float remaining) {
        guardFill.enabled = broken;
        guardFill.rectTransform.anchorMax = new Vector2(broken ? remaining : 0, 0);   // drains right-to-left as the break runs out
        guardLabel.text = broken ? "가드 붕괴" : "가드 유지";
        guardLabel.color = broken ? Gold : InkDim;
        guardPill.color = broken ? new Color(Gold.r, Gold.g, Gold.b, .2f) : new Color(1, 1, 1, .08f);
        guardPill.transform.localScale = Vector3.one * (broken ? 1 + .04f * Mathf.Sin(Time.time * 12) : 1);
    }

    void BuildLegend(Transform root) {
        var pill = Panel(root, "ElementCycle", new Vector2(.5f, 1), new Vector2(0, -20), new Vector2(400, 34), PanelColor);
        pill.sprite = ElementalFx.Rounded; pill.type = Image.Type.Sliced;
        string arrow = $"<color=#{ColorUtility.ToHtmlStringRGB(InkDim)}>  ›  </color>";
        var t = Text(pill.transform, "Cycle", new Vector2(.5f, .5f), Vector2.zero, new Vector2(400, 34), 14,
            string.Join(arrow, new[] { ElementRules.Tag("WATER"), ElementRules.Tag("FIRE"), ElementRules.Tag("AIR"), ElementRules.Tag("EARTH"), ElementRules.Tag("WATER") }),
            Ink, FontStyles.Bold, 2);
        t.alignment = TextAlignmentOptions.Center;
        var sub = Text(root, "CycleHint", new Vector2(.5f, 1), new Vector2(0, -58), new Vector2(330, 18), 11, "각 원소는 오른쪽 원소를 이긴다", InkDim, FontStyles.Bold, 3);
        sub.alignment = TextAlignmentOptions.Center;
    }

    void BuildIncoming(Transform root) {
        var go = new GameObject("Incoming", typeof(RectTransform), typeof(CanvasGroup)); go.transform.SetParent(root, false);
        var r = go.GetComponent<RectTransform>(); r.anchorMin = r.anchorMax = new Vector2(.5f, .72f); r.sizeDelta = new Vector2(600, 120);
        incoming = go.GetComponent<CanvasGroup>(); incoming.alpha = 0; incoming.blocksRaycasts = false;
        var back = Panel(go.transform, "Back", new Vector2(.5f, 1), new Vector2(0, 8), new Vector2(460, 124), PanelColor);
        back.sprite = ElementalFx.Rounded; back.type = Image.Type.Sliced;
        incomingTitle = Text(go.transform, "Title", new Vector2(.5f, 1), new Vector2(0, 0), new Vector2(600, 22), 14, "공격이 날아온다", Ink, FontStyles.Bold, 8);
        incomingElement = Text(go.transform, "Element", new Vector2(.5f, 1), new Vector2(0, -20), new Vector2(600, 56), 46, "", Ink, FontStyles.Bold, 6);
        incomingHint = Text(go.transform, "Hint", new Vector2(.5f, 1), new Vector2(0, -80), new Vector2(600, 24), 14, "", Ink, FontStyles.Bold, 3);
        foreach (var t in new[] { incomingTitle, incomingElement, incomingHint }) { t.alignment = TextAlignmentOptions.Center; Outline(t, .22f); }
    }

    void BuildBanner(Transform root) {
        var go = new GameObject("Banner", typeof(RectTransform), typeof(CanvasGroup)); go.transform.SetParent(root, false);
        var r = go.GetComponent<RectTransform>(); r.anchorMin = r.anchorMax = new Vector2(.5f, .55f); r.sizeDelta = new Vector2(900, 160);
        banner = go.GetComponent<CanvasGroup>(); banner.alpha = 0; banner.blocksRaycasts = false;
        var band = Panel(go.transform, "Band", new Vector2(.5f, .5f), Vector2.zero, new Vector2(2400, 132), new Color(.03f, .04f, .06f, .55f));
        band.raycastTarget = false;
        bannerTitle = Text(go.transform, "Title", new Vector2(.5f, .5f), new Vector2(0, 16), new Vector2(900, 80), 64, "", Ink, FontStyles.Bold, 14);
        bannerSub = Text(go.transform, "Sub", new Vector2(.5f, .5f), new Vector2(0, -38), new Vector2(900, 30), 18, "", InkDim, FontStyles.Bold, 6);
        bannerTitle.alignment = bannerSub.alignment = TextAlignmentOptions.Center;
        Outline(bannerTitle, .18f);
    }

    // ---------- public API ----------
    public void SetHealth(float player, float playerMax, float enemy, float enemyMax) {
        SetBar(playerBar, player / playerMax); SetBar(enemyBar, enemy / enemyMax);
        playerHp.text = $"{Mathf.CeilToInt(player)}<size=60%><color=#{ColorUtility.ToHtmlStringRGB(InkDim)}> / {playerMax:F0}</color></size>";
        enemyHp.text = $"{Mathf.CeilToInt(enemy)}<size=60%><color=#{ColorUtility.ToHtmlStringRGB(InkDim)}> / {enemyMax:F0}</color></size>";
    }

    /// <summary>readiness: 0..1 per element (1 = ready). wallElement: active wall or null; wallReady: 0..1.</summary>
    public void SetSkills(float[] readiness, string wallElement, float wallReady) {
        for (int i = 0; i < 4; i++) {
            var c = chips[i]; float r = Mathf.Clamp01(readiness[i]);
            if (r >= 1 && c.lastReady < 1) c.pulse = 1;
            c.lastReady = r;
            c.pulse = Mathf.Max(0, c.pulse - Time.deltaTime * 3);
            Color el = ElementRules.Color(ElementRules.All[i]);
            c.fill.fillAmount = r;
            c.fill.color = r >= 1 ? el : el * new Color(.55f, .55f, .55f, .9f);
            c.ring.transform.localScale = Vector3.one * (1 + .18f * c.pulse);
            c.letter.color = r >= 1 ? new Color(.05f, .06f, .08f) : Ink;
        }
        if (wallElement != null) {
            wallLabel.text = ElementRules.Name(wallElement) + " 방어벽"; wallLabel.color = new Color(.05f, .06f, .08f);
            wallPill.color = ElementRules.Color(wallElement);
        } else if (wallReady < 1) {
            wallLabel.text = "방어벽"; wallLabel.color = InkDim; wallPill.color = new Color(1, 1, 1, .05f + .1f * wallReady);
        } else {
            wallLabel.text = "방어벽 준비"; wallLabel.color = Ink; wallPill.color = new Color(1, 1, 1, .14f);
        }
    }

    public void SetAttunement(string element) {
        attuneName.text = ElementRules.Name(element); attuneName.color = ElementRules.Color(element);
        attuneDot.color = ElementRules.Color(element);
        attuneDot.rectTransform.anchoredPosition = new Vector2(-30 - attuneName.GetPreferredValues(attuneName.text).x, -88);
        string counter = ElementRules.Counter(element);
        attuneHint.text = $"약점 <b>{ElementRules.Tag(counter)}</b>";
    }

    public void ShowIncoming(string element) {
        string counter = ElementRules.Counter(element);
        incomingElement.text = ElementRules.Name(element); incomingElement.color = ElementRules.Color(element);
        incomingTitle.color = ElementRules.Color(element) * .5f + Ink * .5f;
        incomingHint.text = $"막으면 가드 붕괴  ·  <b>{ElementRules.Tag(counter)}</b> 벽은 반사";
        incomingTarget = 1;
    }
    public void HideIncoming() { incomingTarget = 0; }

    public void Banner(string title, string sub, Color color, float seconds) {
        if (bannerTitle.text != title || Time.time >= bannerUntil) bannerStart = Time.time;
        bannerTitle.text = title; bannerTitle.color = color; bannerSub.text = sub;
        bannerUntil = seconds > 0 ? Time.time + seconds : float.MaxValue;
    }
    public void HideBanner() { bannerUntil = Mathf.Min(bannerUntil, Time.time); }

    /// <summary>Floating combat text at a world position.</summary>
    public void Popup(Vector3 world, string text, Color color, bool big = false) {
        var t = Text(canvasRect, "Popup", new Vector2(0, 0), Vector2.zero, new Vector2(420, 60), big ? 40 : 26, text, color, FontStyles.Bold, 2);
        t.alignment = TextAlignmentOptions.Center; t.rectTransform.pivot = new Vector2(.5f, .5f); Outline(t, .25f);
        popups.Add(new PopupItem { rect = t.rectTransform, text = t, world = world + Random.insideUnitSphere * .15f, born = Time.time, life = big ? 1.3f : 1f, big = big });
    }

    public void Hurt(float strength) { vignetteAlpha = Mathf.Max(vignetteAlpha, .75f * strength); vignetteColor = new Color(.9f, .1f, .08f); Shake(.18f * strength); }
    public void Glow(Color c, float strength) { vignetteAlpha = Mathf.Max(vignetteAlpha, .45f * strength); vignetteColor = c; }
    public void Shake(float amount) { shake = Mathf.Max(shake, amount); }

    // ---------- animation ----------
    void LateUpdate() {
        if (!cam) return;
        float dt = Time.deltaTime;
        // camera shake (decays)
        Vector3 offset = shake > 0 ? new Vector3(Mathf.PerlinNoise(Time.time * 40, 0) - .5f, Mathf.PerlinNoise(0, Time.time * 40) - .5f, 0) * shake : Vector3.zero;
        cam.transform.SetPositionAndRotation(camPos + cam.transform.TransformVector(offset), camRot);
        shake = Mathf.Max(0, shake - dt * .9f);

        vignetteAlpha = Mathf.Max(0, vignetteAlpha - dt * 1.6f);
        vignette.color = new Color(vignetteColor.r, vignetteColor.g, vignetteColor.b, vignetteAlpha);

        AnimateBar(playerBar, dt, true); AnimateBar(enemyBar, dt, false);

        incoming.alpha = Mathf.MoveTowards(incoming.alpha, incomingTarget, dt * (incomingTarget > 0 ? 8 : 3));
        if (incomingTarget > 0) incomingElement.transform.localScale = Vector3.one * (1 + .04f * Mathf.Sin(Time.time * 14));

        float bAge = Time.time - bannerStart;
        float target = Time.time < bannerUntil ? 1 : 0;
        banner.alpha = Mathf.MoveTowards(banner.alpha, target, dt * (target > 0 ? 6 : 2.5f));
        bannerTitle.transform.localScale = Vector3.one * Mathf.Lerp(1.25f, 1f, ElementalFx.EaseOutCubic(Mathf.Clamp01(bAge / .35f)));

        for (int i = popups.Count - 1; i >= 0; i--) {
            var p = popups[i]; float a = (Time.time - p.born) / p.life;
            if (a >= 1 || !p.rect) { if (p.rect) Destroy(p.rect.gameObject); popups.RemoveAt(i); continue; }
            Vector3 sp = cam.WorldToScreenPoint(p.world + Vector3.up * (.7f * ElementalFx.EaseOutCubic(a)));
            if (sp.z < 0) { p.text.alpha = 0; continue; }
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, sp, null, out var local);
            p.rect.anchorMin = p.rect.anchorMax = new Vector2(.5f, .5f);
            p.rect.anchoredPosition = local;
            float pop = a < .12f ? Mathf.Lerp(.4f, 1.15f, a / .12f) : Mathf.Lerp(1.15f, 1f, Mathf.Clamp01((a - .12f) / .15f));
            p.rect.localScale = Vector3.one * pop;
            p.text.alpha = a < .7f ? 1 : 1 - (a - .7f) / .3f;
        }
    }

    void SetBar(Bar b, float v) {
        v = Mathf.Clamp01(v);
        if (v < b.value) b.trailWait = .45f; else b.trailValue = Mathf.Max(b.trailValue, v);
        b.value = v;
    }
    void AnimateBar(Bar b, float dt, bool lowWarning) {
        b.fill.fillAmount = Mathf.MoveTowards(b.fill.fillAmount, b.value, dt * 2.5f);
        if (b.trailWait > 0) b.trailWait -= dt; else b.trailValue = Mathf.MoveTowards(b.trailValue, b.value, dt * .7f);
        b.trail.fillAmount = Mathf.Max(b.trailValue, b.fill.fillAmount);
        Color c = b.color;
        if (lowWarning && b.value < .3f) c = Color.Lerp(b.color, EnemyColor, .5f + .5f * Mathf.Sin(Time.time * 8));
        b.fill.color = c;
    }

    // ---------- builders ----------
    Transform Plate(Transform root, string name, Vector2 anchor, Vector2 pos, Vector2 size, Color accent) {
        var bg = Panel(root, name, anchor, pos, size, PanelColor);
        bg.sprite = ElementalFx.Rounded; bg.type = Image.Type.Sliced;
        var stripe = Panel(bg.transform, "Accent", anchor, new Vector2(anchor.x > .5f ? -6 : 6, -14), new Vector2(3, size.y - 28), accent);
        stripe.raycastTarget = false;
        return bg.transform;
    }
    Bar MakeBar(Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Color color, bool fromRight) {
        var bg = Panel(parent, "Bar", anchor, pos, size, new Color(1, 1, 1, .08f));
        bg.sprite = ElementalFx.Rounded; bg.type = Image.Type.Sliced; bg.pixelsPerUnitMultiplier = 3;
        var b = new Bar { color = color };
        b.trail = Fill(bg.transform, new Color(1f, .93f, .78f, .85f), fromRight);
        b.fill = Fill(bg.transform, color, fromRight);
        return b;
    }
    Image Fill(Transform parent, Color color, bool fromRight) {
        var f = Panel(parent, "Fill", Vector2.zero, Vector2.zero, Vector2.zero, color); Stretch(f.rectTransform);
        f.sprite = ElementalFx.Rounded; f.type = Image.Type.Filled; f.fillMethod = Image.FillMethod.Horizontal;
        f.fillOrigin = fromRight ? (int)Image.OriginHorizontal.Right : (int)Image.OriginHorizontal.Left;
        return f;
    }
    static void Stretch(RectTransform r) { r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero; r.pivot = new Vector2(.5f, .5f); }
    static TMP_Text Text(Transform parent, string name, Vector2 anchor, Vector2 pos, Vector2 size, float fontSize, string text, Color color, FontStyles style, float spacing = 0) {
        var t = Label(parent, name, anchor, pos, size, fontSize);
        t.text = text; t.color = color; t.fontStyle = style; t.characterSpacing = spacing * .35f; t.textWrappingMode = TextWrappingModes.NoWrap; t.richText = true;
        return t;
    }
    static void Outline(TMP_Text t, float width) {
        var m = t.fontMaterial;   // instance per text
        m.EnableKeyword("UNDERLAY_ON");
        m.SetColor("_UnderlayColor", new Color(0, 0, 0, .75f));
        m.SetFloat("_UnderlayDilate", width * 2); m.SetFloat("_UnderlaySoftness", .4f);
        m.SetFloat("_UnderlayOffsetX", .6f); m.SetFloat("_UnderlayOffsetY", -.6f);
    }

    public static Image Panel(Transform parent, string name, Vector2 anchor, Vector2 position, Vector2 size, Color color) {
        var obj = new GameObject(name, typeof(RectTransform), typeof(Image)); obj.transform.SetParent(parent, false);
        var rect = obj.GetComponent<RectTransform>(); rect.anchorMin = anchor; rect.anchorMax = anchor; rect.pivot = anchor;
        rect.anchoredPosition = position; rect.sizeDelta = size;
        var image = obj.GetComponent<Image>(); image.color = color; image.raycastTarget = false; return image;
    }
    public static TMP_Text Label(Transform parent, string name, Vector2 anchor, Vector2 position, Vector2 size, float fontSize) {
        var obj = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)); obj.transform.SetParent(parent, false);
        var text = obj.GetComponent<TMP_Text>(); var rect = text.rectTransform;
        rect.anchorMin = anchor; rect.anchorMax = anchor; rect.pivot = anchor; rect.anchoredPosition = position; rect.sizeDelta = size;
        text.fontSize = fontSize; text.color = Color.white; text.raycastTarget = false;
        var font = KoreanFont;
        if (font) text.font = font; else if (TMP_Settings.instance) text.font = TMP_Settings.defaultFontAsset;
        return text;
    }

    // The bundled LiberationSans has no Hangul. Build a dynamic TMP font from an installed OS font at runtime
    // instead of shipping a font file; it covers Latin and digits as well.
    static TMP_FontAsset koreanFont; static bool koreanTried;
    static readonly string[] KoreanFamilies = { "Malgun Gothic", "맑은 고딕", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Noto Sans KR", "NanumGothic" };
    static readonly string[] KoreanFiles = { "C:/Windows/Fonts/malgun.ttf", "/System/Library/Fonts/AppleSDGothicNeo.ttc" };
    public static TMP_FontAsset KoreanFont {
        get {
            if (koreanTried) return koreanFont;
            koreanTried = true;
            foreach (var family in KoreanFamilies) {
                try { koreanFont = TMP_FontAsset.CreateFontAsset(family, "Regular"); } catch { koreanFont = null; }
                if (koreanFont) break;
            }
            if (!koreanFont)
                foreach (var file in KoreanFiles) {
                    if (!System.IO.File.Exists(file)) continue;
                    try { koreanFont = TMP_FontAsset.CreateFontAsset(file, 0, 90, 9, UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA, 2048, 2048); } catch { koreanFont = null; }
                    if (koreanFont) break;
                }
            if (koreanFont) {
                koreanFont.name = "Korean (runtime)";
                koreanFont.isMultiAtlasTexturesEnabled = true;
                if (TMP_Settings.instance && TMP_Settings.defaultFontAsset) koreanFont.fallbackFontAssetTable = new List<TMP_FontAsset> { TMP_Settings.defaultFontAsset };
            } else Debug.LogWarning("[BattleHUD] No Korean system font found; Hangul text will not render.");
            return koreanFont;
        }
    }
}
