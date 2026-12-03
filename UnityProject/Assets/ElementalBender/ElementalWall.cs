using System.Collections.Generic;
using UnityEngine;

// An elemental wall that rises out of the ground, holds for a while, then sinks back.
// EARTH: a row of standing stones. FIRE / WATER / AIR: a curved curtain of scrolling energy with particles.
public class ElementalWall : MonoBehaviour {
    public string element;
    public BattleSide owner;
    public float width = 2.8f, height = 2.3f;
    public float riseTime = .32f, sinkTime = .4f;
    /// <summary>True while risen far enough to stop projectiles.</summary>
    public bool Solid => !sinking && rise > .45f;
    public bool Sinking => sinking;

    readonly List<(Transform t, float delay, Vector3 up)> parts = new List<(Transform, float, Vector3)>();
    readonly List<(Material m, Vector2 speed)> scrolling = new List<(Material, Vector2)>();
    readonly List<ParticleSystem> emitters = new List<ParticleSystem>();
    float born, holdUntil, rise, sinkStart, shake;
    bool sinking;

    public static ElementalWall Raise(string element, BattleSide owner, Vector3 ground, Vector3 forward, float duration, GameObject rockPrefab) {
        forward.y = 0; if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
        var go = new GameObject($"Wall {element}");
        go.transform.SetPositionAndRotation(ground, Quaternion.LookRotation(forward.normalized));
        var w = go.AddComponent<ElementalWall>();
        w.element = element; w.owner = owner; w.born = Time.time; w.holdUntil = Time.time + duration;
        var box = go.AddComponent<BoxCollider>(); box.isTrigger = true;
        box.size = new Vector3(w.width, w.height, .7f); box.center = new Vector3(0, w.height / 2, .15f);
        w.Build(rockPrefab);
        return w;
    }

    // Points along the gentle arc the wall follows (bulging toward the attacker).
    Vector3 Arc(float u, float y) {
        float x = (u - .5f) * width;
        float z = .35f * (1 - Mathf.Pow(2 * u - 1, 2));
        return new Vector3(x, y, z);
    }

    void Build(GameObject rockPrefab) {
        Color c = ElementRules.Color(element);
        var glow = ElementalFx.Particle(ElementalFx.SoftDot, true);
        if (element == "EARTH") {
            int n = 5;
            for (int i = 0; i < n; i++) {
                float u = (i + .5f) / n;
                Transform rock;
                if (rockPrefab) {
                    rock = Instantiate(rockPrefab, transform).transform;
                    foreach (var col in rock.GetComponentsInChildren<Collider>()) Destroy(col);
                } else {
                    rock = GameObject.CreatePrimitive(PrimitiveType.Cube).transform; Destroy(rock.GetComponent<Collider>());
                    rock.SetParent(transform, false); rock.localScale = new Vector3(.9f, 2.2f, .7f);
                    rock.GetComponent<Renderer>().material.color = new Color(.45f, .42f, .38f);
                    rock.localPosition = Vector3.up * 1.1f;
                }
                rock.localRotation = Quaternion.Euler(Random.Range(-6f, 6f), Random.Range(-25f, 25f) + (i % 2) * 180, Random.Range(-6f, 6f));
                if (rockPrefab) {
                    // Stretch whatever rock mesh this is into a slab: ~0.75 m wide, 1.7-2.3 m tall, 0.6 m deep.
                    Vector3 size = RendererSize(rock);
                    float h = Random.Range(1.7f, 2.1f) * (i == 2 ? 1.12f : 1f);
                    rock.localScale = new Vector3(.78f / size.x, h / size.y, .6f / size.z);
                }
                Vector3 p = Arc(u, 0);
                parts.Add((rock, i * .045f, p));
                rock.localPosition = p + Vector3.down * 3;
            }
            var dust = ElementalFx.Particle(ElementalFx.SoftDot, false);
            emitters.Add(ElementalFx.Emitter(transform, new Vector3(0, .15f, .2f), dust, new Color(.55f, .45f, .33f, .55f), 70,
                new Vector2(.6f, 1.2f), new Vector2(.35f, .8f), new Vector2(.4f, 1.2f), new Vector3(width, .1f, .6f), -.05f));
            emitters.Add(ElementalFx.Emitter(transform, new Vector3(0, .1f, .2f), dust, new Color(.36f, .3f, .24f, .9f), 25,
                new Vector2(.5f, .9f), new Vector2(.05f, .12f), new Vector2(1.5f, 3f), new Vector3(width, .1f, .5f), 1.2f));
            return;
        }
        // Two curtain layers scrolling at different speeds give depth.
        Vector2 flow = element == "WATER" ? new Vector2(0, .9f) : element == "AIR" ? new Vector2(.55f, -.35f) : new Vector2(0, -1.3f);
        AddCurtain(c * (element == "AIR" ? .9f : 1.25f), flow, 1f, 0);
        AddCurtain(c * .8f, new Vector2(flow.x * -.6f, flow.y * .65f), 1.7f, .1f);
        if (element == "FIRE") {
            emitters.Add(ElementalFx.Emitter(transform, new Vector3(0, .2f, .2f), glow, new Color(1f, .55f, .2f, 1), 60,
                new Vector2(.6f, 1.3f), new Vector2(.06f, .16f), new Vector2(1.2f, 2.6f), new Vector3(width, .2f, .4f), -.15f));
            emitters.Add(ElementalFx.Emitter(transform, new Vector3(0, .3f, .2f), glow, new Color(1f, .35f, .08f, .6f), 30,
                new Vector2(.4f, .8f), new Vector2(.5f, .9f), new Vector2(.8f, 1.6f), new Vector3(width, .3f, .3f)));
        } else if (element == "WATER") {
            emitters.Add(ElementalFx.Emitter(transform, new Vector3(0, height, .2f), glow, new Color(.55f, .85f, 1f, 1), 70,
                new Vector2(.5f, .8f), new Vector2(.05f, .12f), new Vector2(0, .3f), new Vector3(width, .1f, .3f), 1.4f));
            emitters.Add(ElementalFx.Emitter(transform, new Vector3(0, .1f, .25f), glow, new Color(.4f, .75f, 1f, .5f), 25,
                new Vector2(.4f, .7f), new Vector2(.4f, .8f), new Vector2(.5f, 1.2f), new Vector3(width, .1f, .4f), .6f));
        } else {
            var wind = ElementalFx.Emitter(transform, new Vector3(0, height * .5f, .2f), glow, new Color(.85f, 1f, .95f, .8f), 55,
                new Vector2(.4f, .8f), new Vector2(.05f, .12f), new Vector2(2f, 3.5f), new Vector3(.4f, height, width), -.1f);
            var sh = wind.shape; sh.rotation = new Vector3(0, 90, 0);
            emitters.Add(wind);
        }
    }

    // Unscaled size of a rock in its own axes (LOD0 only).
    static Vector3 RendererSize(Transform rock) {
        var f = rock.GetComponentInChildren<MeshFilter>();
        if (!f || !f.sharedMesh) return Vector3.one;
        Vector3 s = Vector3.Scale(f.sharedMesh.bounds.size, f.transform.localScale);
        return new Vector3(Mathf.Max(s.x, .01f), Mathf.Max(s.y, .01f), Mathf.Max(s.z, .01f));
    }

    void AddCurtain(Color color, Vector2 scroll, float tiling, float depth) {
        const int cols = 24, rows = 6;
        var verts = new Vector3[(cols + 1) * (rows + 1)]; var uvs = new Vector2[verts.Length]; var colors = new Color[verts.Length];
        var tris = new int[cols * rows * 6];
        for (int y = 0; y <= rows; y++) for (int x = 0; x <= cols; x++) {
            float u = x / (float)cols, v = y / (float)rows; int i = y * (cols + 1) + x;
            verts[i] = Arc(u, v * height) + Vector3.forward * depth;
            uvs[i] = new Vector2(u * tiling * 1.6f, v * tiling);
            // Clamp: sin(PI) is a tiny negative float and Pow(negative, 0.7) = NaN, which bloom smears into a black bar.
            float a = Mathf.Pow(Mathf.Max(0, Mathf.Sin(Mathf.PI * u)), .7f) * (1 - Mathf.Pow(v, 1.6f)) * (.55f + .45f * (1 - v));
            colors[i] = new Color(1, 1, 1, a);
        }
        int k = 0;
        for (int y = 0; y < rows; y++) for (int x = 0; x < cols; x++) {
            int i = y * (cols + 1) + x;
            tris[k++] = i; tris[k++] = i + cols + 1; tris[k++] = i + 1;
            tris[k++] = i + 1; tris[k++] = i + cols + 1; tris[k++] = i + cols + 2;
        }
        var mesh = new Mesh { name = "Curtain", vertices = verts, uv = uvs, colors = colors, triangles = tris };
        mesh.RecalculateBounds();
        var go = new GameObject("Curtain", typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(transform, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        var mat = new Material(ElementalFx.Particle(ElementalFx.Streaks, true));
        mat.SetColor("_BaseColor", color);
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        // A see-through curtain must not cast shadows or write motion vectors (those smear a black edge with TAA/motion blur).
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
        mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        go.AddComponent<ElementalMaterialCleanup>().material = mat;
        scrolling.Add((mat, scroll));
        parts.Add((go.transform, 0, Vector3.zero));
        go.transform.localPosition = Vector3.down * height;
    }

    /// <summary>Shake briefly (a projectile was absorbed).</summary>
    public void Absorb() { shake = .25f; }

    /// <summary>Collapse early (a stronger element broke through the wall's guard).</summary>
    public void Shatter() { shake = .2f; holdUntil = Mathf.Min(holdUntil, Time.time + .12f); }

    /// <summary>Keeps a standing wall up at least until the given time (no effect once it is sinking).</summary>
    public void Hold(float until) { if (!sinking) holdUntil = Mathf.Max(holdUntil, until); }
    public void Sink() { holdUntil = Mathf.Min(holdUntil, Time.time); }

    void Update() {
        float age = Time.time - born;
        if (!sinking && Time.time >= holdUntil) {
            sinking = true; sinkStart = Time.time;
            foreach (var e in emitters) if (e) e.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
        float s = sinking ? 1 - Mathf.Clamp01((Time.time - sinkStart) / sinkTime) : 1;
        rise = sinking ? s : Mathf.Clamp01(age / riseTime);
        float depthDrop = element == "EARTH" ? 3f : height;
        Vector3 jitter = shake > 0 ? Random.insideUnitSphere * .06f * (shake / .25f) : Vector3.zero;
        shake = Mathf.Max(0, shake - Time.deltaTime);
        foreach (var (t, delay, basePos) in parts) {
            if (!t) continue;
            float k = sinking ? ElementalFx.EaseOutCubic(s) : ElementalFx.EaseOutBack(Mathf.Clamp01((age - delay) / riseTime));
            t.localPosition = basePos + Vector3.down * depthDrop * (1 - k) + jitter;
        }
        foreach (var (m, speed) in scrolling) if (m) {
            var off = speed * Time.time; m.SetTextureOffset("_BaseMap", off); m.mainTextureOffset = off;
        }
        if (sinking && s <= 0) Destroy(gameObject, 1.2f);   // let particles finish
        if (sinking && s <= 0) enabled = false;
    }
}
