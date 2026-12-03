using System.Collections;
using System.Collections.Generic;
using INab.VFXAssets;
using UnityEngine;

// Elemental effects. Vefects "Magic Attacks" give the cast flash, the travelling bolt and the impact;
// INab Studio "Character Effects" cover a body: ATTACK = the duelist that was just hit, DEFEND = the rival's attunement aura.
// The character mesh must have Read/Write enabled (Tools/Elemental Bender/Create Environment Scene sets it).
public class ElementalVfx : MonoBehaviour {
    [Header("Attack: effect on the opponent that was hit")]
    public GameObject fireAttack;
    public GameObject waterAttack, earthAttack, airAttack;
    [Header("Defend: aura on the player while the shield lasts")]
    public GameObject fireDefend;
    public GameObject waterDefend, earthDefend, airDefend;
    [Tooltip("Seconds an attack effect stays on the opponent.")]
    public float attackDuration = 1.5f;
    [Tooltip("Seconds particles get to fade out after an effect is stopped.")]
    public float fadeOut = 2.5f;

    [Header("Projectiles (Vefects Stylized Magic Attacks), order: FIRE, WATER, EARTH, AIR")]
    public GameObject[] castPrefabs = new GameObject[4];
    public GameObject[] projectilePrefabs = new GameObject[4];
    public GameObject[] hitPrefabs = new GameObject[4];
    [Tooltip("Rock used by the EARTH wall (scaled into slabs).")]
    public GameObject rockPrefab;
    [Range(0, 1)] public float sfxVolume = .55f;

    // AIR has no wind bolt in the pack: the Sound bolt (rippling rings) recoloured to the AIR colour reads as a gust.
    static readonly string[] MagicFolders = { "Fire", "Water", "Earth", "Sound" };
    static bool Recolour(int i) => i == 3;
    public static string MagicPath(int element, string kind) =>
        $"Assets/Vefects/Stylized VFX URP/Stylized VFX Shuriken/Skills/Magic Attacks/{MagicFolders[element]}/VFX_{MagicFolders[element]}_Magic_{kind}.prefab";
    public const string RockPath = "Assets/Polytope Studio/Lowpoly_Environments/Prefabs/Rocks/PT_Generic_Rock_01.prefab";

    const string Folder = "Assets/INab Studio/Vfx Assets/Character Effects/Effect Prefabs/";
    // Selection: element colour + how the effect reads on a body (burning / soaked / dust / wind vs. a protective lattice).
    public static readonly Dictionary<string,string> DefaultPrefabs = new Dictionary<string,string> {
        {"FIRE ATTACK", "Inferno Fire"},    {"FIRE DEFEND", "Molten Spark"},
        {"WATER ATTACK", "Mist"},           {"WATER DEFEND", "Vol 2/Connect 3"},
        {"EARTH ATTACK", "Vol 2/Local Smoke 2"}, {"EARTH DEFEND", "Holy"},
        {"AIR ATTACK", "Vol 2/Noisy 3"},    {"AIR DEFEND", "Vol 2/Connect 13"},
    };
    public static string DefaultPrefabPath(string key) => Folder + DefaultPrefabs[key] + ".prefab";

    readonly Dictionary<string,(GameObject holder, CharacterEffect effect, Coroutine stop)> active =
        new Dictionary<string,(GameObject,CharacterEffect,Coroutine)>();

    void Awake() {
        #if UNITY_EDITOR
        // Fill empty slots in the Editor so any scene with this component works without manual wiring.
        fireAttack = fireAttack ? fireAttack : Load("FIRE ATTACK");   fireDefend = fireDefend ? fireDefend : Load("FIRE DEFEND");
        waterAttack = waterAttack ? waterAttack : Load("WATER ATTACK"); waterDefend = waterDefend ? waterDefend : Load("WATER DEFEND");
        earthAttack = earthAttack ? earthAttack : Load("EARTH ATTACK"); earthDefend = earthDefend ? earthDefend : Load("EARTH DEFEND");
        airAttack = airAttack ? airAttack : Load("AIR ATTACK");       airDefend = airDefend ? airDefend : Load("AIR DEFEND");
        FillMagic(castPrefabs, "Cast"); FillMagic(projectilePrefabs, "Projectile"); FillMagic(hitPrefabs, "Hit");
        if (!rockPrefab) rockPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(RockPath);
        #endif
    }
    #if UNITY_EDITOR
    static void FillMagic(GameObject[] slots, string kind) {
        for (int i = 0; i < slots.Length && i < 4; i++)
            if (!slots[i]) slots[i] = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(MagicPath(i, kind));
    }
    #endif

    GameObject Magic(GameObject[] slots, string element) {
        int i = ElementRules.Index(element);
        return i >= 0 && slots != null && i < slots.Length ? slots[i] : null;
    }
    Color? MagicTint(string element) => Recolour(ElementRules.Index(element)) ? ElementRules.Color(element) * 1.6f : (Color?)null;

    // Vefects effects are authored pointing along +X (their demo spawns them unrotated and shoots along +X).
    // This turns that axis onto Unity's forward (+Z), so "rot * Axis" points an effect along rot's forward.
    public static readonly Quaternion Axis = Quaternion.Euler(0, -90, 0);

    /// <summary>Flash at the caster's hand.</summary>
    /// <param name="circle">Show the magic circle (off for the player: it would fill the view right in front of the camera).</param>
    public void CastFx(string element, Vector3 pos, Quaternion rot, float scale = .7f, bool circle = true) {
        var go = ElementalFx.Spawn(Magic(castPrefabs, element), pos, rot * Axis, scale, 3, MagicTint(element));
        if (go && !circle)
            foreach (var r in go.GetComponentsInChildren<ParticleSystemRenderer>())
                if (r.sharedMaterial && r.sharedMaterial.name.Contains("Pentacle")) r.enabled = false;
        Volume(go);
    }
    /// <summary>The travelling bolt (no lifetime: the projectile releases it on impact).</summary>
    public GameObject ProjectileVisual(string element, Vector3 at, float scale = .8f) {
        // Spawned with Axis so that, once parented to the projectile (local rotation kept), it points along the flight.
        // Spawn where it is launched: particle bounds start at the spawn point, and a system spawned far away is culled.
        var go = ElementalFx.Spawn(Magic(projectilePrefabs, element), at, Axis, scale, 0, MagicTint(element));
        if (!go) { go = new GameObject("Bolt"); go.transform.SetPositionAndRotation(at, Axis); }
        // Readability layer on top of the pack effect: a bright element-coloured core and a world-space comet tail,
        // so a bolt reads against any sky (the pack's AIR/EARTH bolts are pale against a sunset).
        var glow = ElementalFx.Particle(ElementalFx.SoftDot, true);
        Color c = ElementRules.Color(element);
        float k = scale / .8f;
        ElementalFx.Emitter(go.transform, Vector3.zero, glow, c * 1.6f, 45, new Vector2(.12f, .2f), new Vector2(.55f, .75f) * k, Vector2.zero, Vector3.one * .02f, 0, true);
        ElementalFx.Emitter(go.transform, Vector3.zero, glow, Color.white, 30, new Vector2(.1f, .16f), new Vector2(.22f, .3f) * k, Vector2.zero, Vector3.one * .02f, 0, true);
        ElementalFx.Emitter(go.transform, Vector3.zero, glow, c, 90, new Vector2(.35f, .55f), new Vector2(.18f, .38f) * k, new Vector2(0, .25f), Vector3.one * .12f * k);
        Volume(go, .6f);
        return go;
    }
    /// <summary>Impact burst; <paramref name="direction"/> is the way the splash travels (the bolt's flight).</summary>
    public void HitFx(string element, Vector3 pos, Vector3 direction, float scale = 1) {
        direction.y = 0; if (direction.sqrMagnitude < 1e-4f) direction = Vector3.forward;
        var go = ElementalFx.Spawn(Magic(hitPrefabs, element), pos, Quaternion.LookRotation(direction) * Axis, scale, 4, MagicTint(element));
        Volume(go);
    }
    void Volume(GameObject go, float k = 1) {
        if (!go) return;
        foreach (var a in go.GetComponentsInChildren<AudioSource>()) a.volume *= sfxVolume * k;
    }
    #if UNITY_EDITOR
    static GameObject Load(string key) => UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(DefaultPrefabPath(key));
    #endif

    public GameObject PrefabFor(string element, string action) {
        bool defend = action == "DEFEND";
        switch (element) {
            case "FIRE": return defend ? fireDefend : fireAttack;
            case "WATER": return defend ? waterDefend : waterAttack;
            case "EARTH": return defend ? earthDefend : earthAttack;
            case "AIR": return defend ? airDefend : airAttack;
        }
        return null;
    }

    /// <summary>Covers <paramref name="target"/> with the element's effect for <paramref name="duration"/> seconds.
    /// Returns false when no prefab or no usable mesh is available (caller can fall back to a simple flash).</summary>
    public bool Play(string element, string action, GameObject target, float duration) {
        var prefab = PrefabFor(element, action);
        var body = BodyRenderer(target);
        if (!prefab || !body) return false;
        var mesh = UniformMeshSamplingHelper.RendererToMesh(body);
        if (!mesh || !mesh.isReadable) {
            Debug.LogWarning($"[ElementalVfx] {body.name} mesh is not Read/Write enabled; INab effect skipped.");
            return false;
        }
        string key = target.GetEntityId() + " " + action;   // one attack and one defend effect per character
        Stop(key, 0);

        var holder = new GameObject($"VFX {element} {action}");
        holder.transform.SetParent(target.transform, false);
        var effect = holder.AddComponent<CharacterEffect>();
        effect.effectName = element + " " + action;
        effect.meshRenderer = body;
        effect.SetNewEffectPrefab(prefab);
        active[key] = (holder, effect, StartCoroutine(Run(key, effect, duration)));
        return true;
    }

    IEnumerator Run(string key, CharacterEffect effect, float duration) {
        // CharacterEffect.Start() (next frame) re-bakes the mesh and calls VisualEffect.Reinit(),
        // which would wipe a Play sent in the same frame it was added. Start once it has run.
        yield return null;
        if (effect) effect.StartEffect();
        yield return new WaitForSeconds(duration);
        Stop(key, fadeOut);
    }

    public void StopOn(GameObject target, string action) { if (target) Stop(target.GetEntityId() + " " + action, fadeOut); }

    void Stop(string key, float destroyDelay) {
        if (!active.TryGetValue(key, out var entry)) return;
        active.Remove(key);
        if (entry.stop != null) StopCoroutine(entry.stop);
        if (entry.effect) entry.effect.StopEffect();
        if (entry.holder) Destroy(entry.holder, destroyDelay);
    }

    // Mixamo bots have a joints mesh and a surface mesh; the surface has the most vertices.
    static Renderer BodyRenderer(GameObject target) {
        Renderer best = null; int most = -1;
        foreach (var r in target.GetComponentsInChildren<SkinnedMeshRenderer>()) {
            int n = r.sharedMesh ? r.sharedMesh.vertexCount : 0;
            if (n > most) { most = n; best = r; }
        }
        if (best) return best;
        foreach (var r in target.GetComponentsInChildren<MeshRenderer>()) {
            var f = r.GetComponent<MeshFilter>();
            int n = f && f.sharedMesh ? f.sharedMesh.vertexCount : 0;
            if (n > most) { most = n; best = r; }
        }
        return best;
    }

    void OnDestroy() {
        foreach (var entry in active.Values) if (entry.holder) Destroy(entry.holder);
        active.Clear();
    }
}
