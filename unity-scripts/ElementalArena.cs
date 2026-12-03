using System.Collections;
using UnityEngine;

// 1 vs 1 elemental duel. Attach to an empty GameObject, or use Tools/Elemental Bender/Create Demo Scene (plain stage)
// or Create Environment Scene (inside Polytope Environment_Free). Positions are relative to this GameObject:
// the player stands 2 m to its left, the rival 6 m ahead.
//
// ATTACK gesture (one hand): an elemental bolt flies at the rival and damages it on contact.
// DEFEND gesture (two-hand pose): an elemental wall rises in front of the player. Any rival bolt that strikes the wall is blocked.
// Element cycle (ElementRules): WATER > FIRE > AIR > EARTH > WATER.
//   * Bolts deal x1.5 to a rival attuned to the element they beat, x0.5 to one attuned to the element that beats them.
//   * A wall that beats the incoming bolt COUNTERS: it fires a bolt of its own element back.
//     A wall beaten by the incoming bolt still blocks it but shatters.
// GUARD: the rival is normally guarded (bolts deal x0.6). Blocking its bolt BREAKS the guard: for a few seconds it
//   staggers, cannot attack and takes x1.5 (a COUNTER breaks it longer). A shattered wall blocks but does not break.
//   Getting hit instead costs more HP and makes the player flinch (no attacks for a moment).
// The rival is attuned to one element, telegraphs each bolt, and shifts its attunement every few attacks.
public class ElementalArena : MonoBehaviour {
    public GameObject playerModelPrefab, enemyModelPrefab;
    [Tooltip("Build the plain floor and platforms. Turn off when the arena sits inside an environment scene.")]
    public bool buildStage = true;

    [Header("Duel")]
    public float playerMaxHp = 100;
    public float enemyMaxHp = 200;
    public float boltDamage = 20, counterDamage = 20, enemyDamage = 20;
    public float boltSpeed = 14;
    [Tooltip("Rival bolts fly slowly so there is time to read the element and raise the right wall.")]
    public float enemyBoltSpeed = 3;
    [Tooltip("Seconds before the same element can be thrown again.")]
    public float attackCooldown = 1f;
    [Tooltip("Seconds a wall stands.")]
    public float wallSeconds = 2.5f;
    public float wallCooldown = .6f;

    [Header("Guard")]
    [Tooltip("Damage multiplier while the rival's guard is up.")]
    public float guardedMultiplier = .6f;
    [Tooltip("Damage multiplier while the rival's guard is broken.")]
    public float brokenMultiplier = 1.5f;
    [Tooltip("Seconds the guard stays broken after a block / after a counter.")]
    public float breakSeconds = 3f, counterBreakSeconds = 4.5f;
    [Tooltip("Seconds the player cannot attack after being hit.")]
    public float flinchSeconds = .8f;

    [Header("Rival")]
    [Tooltip("Seconds of warning before the rival throws.")]
    public float enemyWindup = 1.1f;
    public Vector2 enemyInterval = new Vector2(3f, 4.5f);
    [Tooltip("The rival changes element after this many attacks.")]
    public int shiftEvery = 2;
    public float restartSeconds = 6;

    public float PlayerHp => playerHp;
    public float EnemyHp => enemyHp;
    public int Hits { get; private set; }
    public int Blocks { get; private set; }
    public bool GuardBroken => Time.time < brokenUntil;

    enum Phase { Intro, Fight, Over }
    Phase phase;
    ElementalReceiver receiver;
    BattlePresentation hud;
    ElementalVfx vfx;
    GameObject playerBody, enemyBody;
    ElementalHurtbox playerHurt, enemyHurt;
    Vector3 playerHome, enemyHome; Quaternion playerRot, enemyRot;
    ElementalWall wall;
    float playerHp, enemyHp, phaseStart, nextEnemyAttack, windupEnd, wallReady, globalReady, brokenUntil, flinchUntil;
    float lastBreakLength = 1;
    bool wasBroken;
    Coroutine stagger;
    readonly float[] attackReady = new float[4];
    bool charging, enemyBoltInFlight;
    string attunement;
    int enemyAttacks;

    void Start() {
        Application.runInBackground = true;
        if (!GetComponent<PythonCameraLauncher>()) gameObject.AddComponent<PythonCameraLauncher>();
        receiver = GetComponent<ElementalReceiver>();
        if (!receiver) receiver = gameObject.AddComponent<ElementalReceiver>();
        receiver.CastAction += Cast;
        vfx = GetComponent<ElementalVfx>();
        if (!vfx) vfx = gameObject.AddComponent<ElementalVfx>();
        Camera cam = Camera.main;
        if (!cam) cam = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener)).GetComponent<Camera>();
        cam.tag = "MainCamera";
        if (buildStage) {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.035f, 0.045f, 0.075f);
        } else cam.clearFlags = CameraClearFlags.Skybox;   // keep the environment's sky
        if (FindAnyObjectByType<Light>() == null) {
            var light = new GameObject("Arena Light", typeof(Light)).GetComponent<Light>();
            light.type = LightType.Directional; light.transform.rotation = Quaternion.Euler(45, -30, 0);
        }
        if (buildStage) Visual(PrimitiveType.Cube, transform.TransformPoint(0, -0.2f, 4), new Vector3(14, 0.3f, 18), new Color(0.12f, 0.15f, 0.2f));
        playerHome = Ground(transform.TransformPoint(-2, 0, 0));
        enemyHome = Ground(transform.TransformPoint(2, 0, 6));
        float facing = Mathf.Atan2(enemyHome.x - playerHome.x, enemyHome.z - playerHome.z) * Mathf.Rad2Deg;
        playerBody = Character(playerModelPrefab, playerHome, Color.cyan, "DuelPlayer", facing);
        playerBody.transform.localScale = Vector3.one * 1.3f;
        enemyBody = Character(enemyModelPrefab, enemyHome, new Color(.9f, .35f, .2f), "DuelEnemy", facing + 180);
        playerRot = playerBody.transform.rotation; enemyRot = enemyBody.transform.rotation;
        playerHurt = ElementalHurtbox.Add(playerBody, BattleSide.Player, 1.75f * 1.3f);
        enemyHurt = ElementalHurtbox.Add(enemyBody, BattleSide.Enemy, 1.75f);
        if (buildStage) {
            Visual(PrimitiveType.Cylinder, playerHome + new Vector3(0, -.03f, 0), new Vector3(2.4f, .05f, 1.8f), new Color(.2f, .3f, .38f));
            Visual(PrimitiveType.Cylinder, enemyHome + new Vector3(0, -.03f, 0), new Vector3(2.4f, .05f, 1.8f), new Color(.3f, .25f, .25f));
        }
        hud = gameObject.AddComponent<BattlePresentation>(); hud.Build(cam, transform);
        ResetRound();
    }

    // ---------- round flow ----------
    void ResetRound() {
        StopAllCoroutines();
        foreach (var p in FindObjectsByType<ElementalProjectile>()) Destroy(p.gameObject);
        if (wall) Destroy(wall.gameObject);
        playerBody.transform.SetPositionAndRotation(playerHome, playerRot);
        enemyBody.transform.SetPositionAndRotation(enemyHome, enemyRot);
        playerHp = playerMaxHp; enemyHp = enemyMaxHp; Hits = Blocks = 0;
        for (int i = 0; i < 4; i++) attackReady[i] = 0;
        wallReady = globalReady = brokenUntil = flinchUntil = 0; charging = enemyBoltInFlight = wasBroken = false; enemyAttacks = 0;
        stagger = null;
        Attune(ElementRules.All[Random.Range(0, 4)]);
        hud.HideIncoming();
        hud.SetHealth(playerHp, playerMaxHp, enemyHp, enemyMaxHp);
        phase = Phase.Intro; phaseStart = Time.time;
        hud.Banner("결투", "한 손  ·  공격        두 손  ·  방어벽        막아내면 가드 붕괴", BattlePresentation.Ink, 2.2f);
    }

    void Attune(string element) {
        attunement = element;
        vfx.Play(element, "DEFEND", enemyBody, 3600);
        hud.SetAttunement(element);
    }

    void Update() {
        if (!playerBody) return;
        float t = Time.time;
        if (phase == Phase.Intro && t - phaseStart > 2.4f) {
            phase = Phase.Fight; nextEnemyAttack = t + 2f;
            hud.Banner("시작!", "", BattlePresentation.Ink, .9f);
        }
        if (phase == Phase.Fight) EnemyBrain(t);
        if (wasBroken && !GuardBroken) {   // guard restored
            wasBroken = false;
            if (phase == Phase.Fight) {
                vfx.Play(attunement, "DEFEND", enemyBody, 3600);
                hud.Popup(enemyHurt.Center + Vector3.up * .9f, "가드 회복", BattlePresentation.InkDim);
            }
        }
        hud.SetGuard(GuardBroken, Mathf.Clamp01((brokenUntil - t) / lastBreakLength));
        // A wall raised on the telegraph stays up until the incoming bolt lands, so reacting early is never punished.
        if (wall && enemyBoltInFlight) wall.Hold(t + .4f);
        if (phase == Phase.Over) {
            int left = Mathf.CeilToInt(restartSeconds - (t - phaseStart));
            bool won = enemyHp <= 0;
            hud.Banner(won ? "승리" : "패배", $"{Mathf.Max(0, left)}초 후 다음 결투  ·  R 키로 바로 재시작",
                won ? BattlePresentation.PlayerColor : BattlePresentation.EnemyColor, 0);
            if (left <= 0 || RestartPressed()) ResetRound();
        }
        var ready = new float[4];
        float flinch = 1 - Mathf.Clamp01((flinchUntil - t) / flinchSeconds);
        for (int i = 0; i < 4; i++) ready[i] = Mathf.Min(flinch, 1 - Mathf.Clamp01((attackReady[i] - t) / attackCooldown));
        bool wallUp = wall && !wall.Sinking;
        hud.SetSkills(ready, wallUp ? wall.element : null, 1 - Mathf.Clamp01((wallReady - t) / wallCooldown));
        hud.SetHealth(playerHp, playerMaxHp, enemyHp, enemyMaxHp);
        if (hud.Preview) hud.Preview.SetLink(receiver.Connected, receiver.LastTransitMs);
    }

    static bool RestartPressed() {
        #if ENABLE_INPUT_SYSTEM
        return UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.rKey.wasPressedThisFrame;
        #else
        return Input.GetKeyDown(KeyCode.R);
        #endif
    }

    void EnemyBrain(float t) {
        if (GuardBroken) return;   // staggered: no attacks
        if (!charging && !enemyBoltInFlight && t >= nextEnemyAttack) {
            if (enemyAttacks > 0 && enemyAttacks % Mathf.Max(1, shiftEvery) == 0) {
                string next; do next = ElementRules.All[Random.Range(0, 4)]; while (next == attunement);
                Attune(next);
                hud.Popup(enemyHurt.Center + Vector3.up * .9f, ElementRules.Name(next) + " 속성으로 전환", ElementRules.Color(next));
            }
            charging = true; windupEnd = t + enemyWindup;
            hud.ShowIncoming(attunement);
            vfx.CastFx(attunement, Hand(enemyBody), Quaternion.LookRotation(playerHurt.Center - Hand(enemyBody)));
        }
        if (charging && t >= windupEnd) {
            charging = false; enemyBoltInFlight = true; enemyAttacks++;
            Vector3 from = Hand(enemyBody);
            var bolt = ElementalProjectile.Launch(attunement, BattleSide.Enemy, from, () => playerHurt.Center, enemyBoltSpeed, vfx.ProjectileVisual(attunement, from, 1.3f), .45f);   // larger: it must be read from afar
            bolt.Impact += OnImpact;
            nextEnemyAttack = t + Random.Range(enemyInterval.x, enemyInterval.y);
        }
    }

    // ---------- player gestures ----------
    void Cast(string element, string action) {
        int i = ElementRules.Index(element);
        if (phase != Phase.Fight || i < 0) return;
        float t = Time.time;
        if (action == "DEFEND") {
            if (t < wallReady || (wall && !wall.Sinking && wall.element == element)) return;
            if (wall) wall.Sink();
            Vector3 dir = enemyHome - playerHome; dir.y = 0;
            Vector3 spot = Ground(playerHome + dir.normalized * 1.7f);
            wall = ElementalWall.Raise(element, BattleSide.Player, spot, dir, wallSeconds, vfx.rockPrefab);
            wallReady = t + wallCooldown;
            vfx.HitFx(element, spot + Vector3.up * .3f, dir, .5f);
            hud.Shake(element == "EARTH" ? .12f : .05f);
            return;
        }
        if (t < attackReady[i] || t < globalReady || t < flinchUntil) return;
        attackReady[i] = t + attackCooldown; globalReady = t + .3f;
        Vector3 from = Hand(playerBody);
        vfx.CastFx(element, from, Quaternion.LookRotation(enemyHurt.Center - from), .25f, false);
        var bolt = ElementalProjectile.Launch(element, BattleSide.Player, from, () => enemyHurt.Center, boltSpeed, vfx.ProjectileVisual(element, from));
        bolt.Impact += OnImpact;
    }

    // ---------- impacts ----------
    void OnImpact(ElementalProjectile p, ElementalWall w, ElementalHurtbox body) {
        Vector3 at = p.transform.position;
        if (p.owner == BattleSide.Enemy) { enemyBoltInFlight = false; hud.HideIncoming(); }
        vfx.HitFx(p.element, at, p.transform.forward, w ? .5f : p.owner == BattleSide.Enemy ? .3f : .9f);   // smaller near the camera
        if (phase != Phase.Fight) return;

        if (w) {   // defended
            Blocks++;
            string we = w.element;
            if (ElementRules.Beats(we, p.element)) {
                w.Absorb();
                hud.Popup(at + Vector3.up * .4f, "반사!", ElementRules.Color(we), true);
                hud.Glow(ElementRules.Color(we), .8f);
                BreakGuard(counterBreakSeconds);
                var back = ElementalProjectile.Launch(we, BattleSide.Player, at, () => enemyHurt.Center, boltSpeed, vfx.ProjectileVisual(we, at));
                back.reflected = true; back.Impact += OnImpact;
            } else if (ElementRules.Beats(p.element, we)) {
                w.Shatter();
                hud.Popup(at + Vector3.up * .4f, "방어 성공", BattlePresentation.Ink, true);
                hud.Popup(at, "방어벽 파괴", ElementRules.Color(p.element));
                hud.Shake(.1f);
            } else {
                w.Absorb();
                hud.Popup(at + Vector3.up * .4f, "방어 성공", BattlePresentation.Ink, true);
                hud.Shake(.05f);
                BreakGuard(breakSeconds);
            }
            return;
        }
        if (!body) body = p.owner == BattleSide.Player ? enemyHurt : playerHurt;
        if (body.side == BattleSide.Enemy) {
            float mult = ElementRules.Multiplier(p.element, attunement);
            bool broken = GuardBroken;
            float dmg = Mathf.Round((p.reflected ? counterDamage : boltDamage) * mult * (broken ? brokenMultiplier : guardedMultiplier));
            enemyHp = Mathf.Max(0, enemyHp - dmg); Hits++;
            vfx.Play(p.element, "ATTACK", enemyBody, 1f);
            hud.Popup(at, "-" + dmg, broken ? BattlePresentation.Gold : ElementRules.Color(p.element), broken || mult > 1);
            string note = mult > 1 ? "효과 굉장!" : mult < 1 ? "효과 미미" : null;
            if (!broken) note = note == null ? "가드됨" : note + "  ·  가드됨";
            if (note != null) hud.Popup(at + Vector3.up * .45f, note, mult > 1 ? ElementRules.Color(p.element) : BattlePresentation.InkDim);
            hud.Shake(broken ? .12f : mult > 1 ? .08f : .04f);
            if (enemyHp <= 0) End(true);
        } else {
            playerHp = Mathf.Max(0, playerHp - enemyDamage);
            vfx.Play(p.element, "ATTACK", playerBody, 1f);
            hud.Popup(at, "-" + enemyDamage, BattlePresentation.EnemyColor, true);
            hud.Hurt(1);
            flinchUntil = Time.time + flinchSeconds;
            if (playerHp <= 0) End(false);
        }
    }

    void BreakGuard(float seconds) {
        lastBreakLength = seconds;
        brokenUntil = Time.time + seconds; wasBroken = true;
        charging = false; hud.HideIncoming();
        nextEnemyAttack = Mathf.Max(nextEnemyAttack, brokenUntil + 1f);
        vfx.StopOn(enemyBody, "DEFEND");   // the attunement aura is the guard
        hud.Popup(enemyHurt.Center + Vector3.up * 1.1f, "가드 붕괴!", BattlePresentation.Gold, true);
        hud.Glow(BattlePresentation.Gold, .6f);
        if (stagger != null) StopCoroutine(stagger);
        stagger = StartCoroutine(Stagger(enemyBody));
    }

    // Lean back while the guard is broken, then straighten up.
    IEnumerator Stagger(GameObject body) {
        Quaternion upright = enemyRot, leaned = Quaternion.AngleAxis(-14, body.transform.right) * enemyRot;
        for (float t = 0; t < 1; t += Time.deltaTime / .15f) { body.transform.rotation = Quaternion.Slerp(upright, leaned, t); yield return null; }
        while (GuardBroken) { body.transform.rotation = leaned * Quaternion.Euler(0, Mathf.Sin(Time.time * 9) * 2, 0); yield return null; }
        for (float t = 0; t < 1; t += Time.deltaTime / .3f) { body.transform.rotation = Quaternion.Slerp(leaned, upright, t); yield return null; }
        body.transform.rotation = upright; stagger = null;
    }

    void End(bool won) {
        if (stagger != null) { StopCoroutine(stagger); stagger = null; }
        enemyBody.transform.rotation = enemyRot;
        brokenUntil = 0; wasBroken = false;
        phase = Phase.Over; phaseStart = Time.time; charging = false;
        hud.HideIncoming();
        if (wall) wall.Sink();
        vfx.StopOn(enemyBody, "DEFEND");
        StartCoroutine(Topple(won ? enemyBody : playerBody));
    }

    IEnumerator Topple(GameObject body) {
        Quaternion from = body.transform.rotation, to = Quaternion.AngleAxis(-85, body.transform.right) * from;
        Vector3 start = body.transform.position;
        for (float t = 0; t < 1; t += Time.deltaTime / .7f) {
            float k = t * t;
            body.transform.SetPositionAndRotation(start + Vector3.down * .15f * k, Quaternion.Slerp(from, to, k));
            yield return null;
        }
    }

    // ---------- helpers ----------
    // Casting point: the right hand when the rig is humanoid, otherwise in front of the chest.
    static Vector3 Hand(GameObject body) {
        var anim = body.GetComponentInChildren<Animator>();
        if (anim && anim.isHuman) {
            var hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            if (hand) return hand.position + body.transform.forward * .25f;
        }
        float s = body.transform.lossyScale.y;
        return body.transform.position + Vector3.up * 1.25f * s + body.transform.forward * .45f;
    }

    // Stand on the environment's terrain when there is one; otherwise keep the arena's own height.
    public static Vector3 Ground(Vector3 p) {
        foreach (var hit in Physics.RaycastAll(p + Vector3.up * 50, Vector3.down, 100, ~0, QueryTriggerInteraction.Ignore))
            if (hit.collider is TerrainCollider) return hit.point;
        return p;
    }
    GameObject Character(GameObject prefab, Vector3 position, Color color, string name, float facing) {
        if (prefab) {
            var model = Instantiate(prefab, position, Quaternion.Euler(0, facing, 0)); model.name = name; return model;
        }
        var root = new GameObject(name); root.transform.position = position;
        // Rig-free human-shaped stand-ins.
        Part(root, PrimitiveType.Sphere, new Vector3(0, 1.85f, 0), Vector3.one * .44f, new Color(.9f, .7f, .52f));
        Part(root, PrimitiveType.Capsule, new Vector3(0, 1.13f, 0), new Vector3(.58f, .45f, .4f), color);
        foreach (float side in new[] { -1f, 1f }) {
            Part(root, PrimitiveType.Capsule, new Vector3(side * .4f, 1.1f, .06f), new Vector3(.17f, .34f, .17f), color);
            Part(root, PrimitiveType.Capsule, new Vector3(side * .19f, .43f, 0), new Vector3(.22f, .37f, .22f), new Color(.13f, .18f, .26f));
            Part(root, PrimitiveType.Sphere, new Vector3(side * .08f, 1.88f, .2f), Vector3.one * .055f, Color.black);
        }
        root.transform.rotation = Quaternion.Euler(0, facing, 0); return root;
    }
    void Part(GameObject root, PrimitiveType type, Vector3 position, Vector3 scale, Color color) {
        var part = Visual(type, root.transform.position + position, scale, color); part.transform.SetParent(root.transform, true);
    }
    GameObject Visual(PrimitiveType type, Vector3 pos, Vector3 scale, Color color) {
        var obj = GameObject.CreatePrimitive(type); obj.transform.position = pos; obj.transform.localScale = scale;
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (!shader) shader = Shader.Find("Standard");
        var material = new Material(shader); material.color = color;
        obj.GetComponent<Renderer>().sharedMaterial = material;
        obj.AddComponent<ElementalMaterialCleanup>().material = material;
        var collider = obj.GetComponent<Collider>(); if (collider) Destroy(collider);
        return obj;
    }
    void OnDestroy() { if (receiver) receiver.CastAction -= Cast; }
}
