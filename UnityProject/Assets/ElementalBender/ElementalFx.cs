using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Procedural textures, materials and particle helpers shared by walls, projectiles and the HUD.
public static class ElementalFx {
    static Texture2D softDot, streaks, vignette, circle, rounded;
    static Sprite circleSprite, roundedSprite, vignetteSprite;
    static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();

    public static Texture2D SoftDot => softDot ? softDot : softDot = Make(64, 64, TextureWrapMode.Clamp, (u, v) => {
        float d = Vector2.Distance(new Vector2(u, v), new Vector2(.5f, .5f)) * 2;
        float a = Mathf.Clamp01(1 - d); return new Color(1, 1, 1, a * a);
    });
    // Vertical streaks that tile vertically: the wall curtains scroll this texture.
    public static Texture2D Streaks => streaks ? streaks : streaks = Make(128, 128, TextureWrapMode.Repeat, (u, v) => {
        float s = Mathf.PerlinNoise(u * 9f, 3.7f); s = Mathf.SmoothStep(0, 1, s);
        float wave = .55f + .45f * Mathf.Sin(2 * Mathf.PI * (v * 2 + Mathf.PerlinNoise(u * 5, 1.3f) * 3));
        float fine = .7f + .3f * Mathf.Sin(2 * Mathf.PI * (v * 5 + u * 3));
        return new Color(1, 1, 1, Mathf.Clamp01(s * wave * fine * 1.4f));
    });

    public static Sprite Circle => circleSprite ? circleSprite : circleSprite = Sprite.Create(
        circle = Make(128, 128, TextureWrapMode.Clamp, (u, v) => {
            float d = Vector2.Distance(new Vector2(u, v), new Vector2(.5f, .5f)) * 128;
            return new Color(1, 1, 1, Mathf.Clamp01(64 - d));
        }), new Rect(0, 0, 128, 128), new Vector2(.5f, .5f), 100);

    // 9-sliced rounded rectangle (radius 12 px).
    public static Sprite Rounded => roundedSprite ? roundedSprite : roundedSprite = Sprite.Create(
        rounded = Make(48, 48, TextureWrapMode.Clamp, (u, v) => {
            float x = u * 48, y = v * 48, r = 12;
            float dx = Mathf.Max(0, Mathf.Max(r - x, x - (48 - r))), dy = Mathf.Max(0, Mathf.Max(r - y, y - (48 - r)));
            return new Color(1, 1, 1, Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy) + .5f));
        }), new Rect(0, 0, 48, 48), new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect, new Vector4(16, 16, 16, 16));

    public static Sprite Vignette => vignetteSprite ? vignetteSprite : vignetteSprite = Sprite.Create(
        vignette = Make(256, 256, TextureWrapMode.Clamp, (u, v) => {
            float d = Vector2.Distance(new Vector2(u, v), new Vector2(.5f, .5f)) * 1.6f;
            return new Color(1, 1, 1, Mathf.Clamp01(Mathf.Pow(d, 2.4f)));
        }), new Rect(0, 0, 256, 256), new Vector2(.5f, .5f), 100);

    static Texture2D Make(int w, int h, TextureWrapMode wrap, System.Func<float, float, Color> f) {
        var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = wrap, name = "ElementalFx" };
        var px = new Color[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = f((x + .5f) / w, (y + .5f) / h);
        t.SetPixels(px); t.Apply(true, true);
        return t;
    }

    /// <summary>URP particle material. additive: glow; otherwise alpha blended (dust, smoke).</summary>
    public static Material Particle(Texture tex, bool additive) {
        string key = tex.GetEntityId() + (additive ? "+" : "a");
        if (materials.TryGetValue(key, out var cached) && cached) return cached;
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        var m = new Material(shader ? shader : Shader.Find("Sprites/Default")) { name = "ElementalFx " + key };
        m.SetTexture("_BaseMap", tex); m.mainTexture = tex;
        m.SetFloat("_Surface", 1); m.SetFloat("_Blend", additive ? 2 : 0);
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        m.SetFloat("_DstBlendAlpha", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        m.SetFloat("_ZWrite", 0); m.SetFloat("_Cull", 0);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)RenderQueue.Transparent;
        materials[key] = m;
        return m;
    }

    /// <summary>A simple procedural particle system (used for wall embers, droplets, dust, wind).</summary>
    public static ParticleSystem Emitter(Transform parent, Vector3 localPos, Material mat, Color color, float rate,
                                         Vector2 life, Vector2 size, Vector2 speed, Vector3 boxSize, float gravity = 0, bool local = false) {
        var go = new GameObject("Emitter"); go.transform.SetParent(parent, false); go.transform.localPosition = localPos;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 1; main.loop = true; main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
        main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
        main.startColor = color; main.gravityModifier = gravity;
        main.simulationSpace = local ? ParticleSystemSimulationSpace.Local : ParticleSystemSimulationSpace.World;
        main.maxParticles = 400; main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        var em = ps.emission; em.rateOverTime = rate;
        var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = boxSize;
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                  new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, .15f), new GradientAlphaKey(.8f, .6f), new GradientAlphaKey(0, 1) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = mat;
        ps.Play();
        return ps;
    }

    /// <summary>Instantiate a Vefects (or any) particle prefab, optionally recoloured, and destroy it when done.</summary>
    public static GameObject Spawn(GameObject prefab, Vector3 pos, Quaternion rot, float scale, float life, Color? tint = null, Transform parent = null) {
        if (!prefab) return null;
        var go = Object.Instantiate(prefab, pos, rot, parent);
        go.transform.localScale = prefab.transform.localScale * scale;
        // Vefects demo projectiles carry a driver script that moves and destroys them; this game moves them itself.
        foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>()) if (mb.GetType().Name == "MagicAttacks_Projectile") Object.Destroy(mb);
        foreach (var ps in go.GetComponentsInChildren<ParticleSystem>()) {
            var main = ps.main; main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;   // never pause while moving into view
            // Screen-space distortion and full-screen lens flares smear the whole view this close to the camera.
            var r = ps.GetComponent<ParticleSystemRenderer>();
            var m = r ? r.sharedMaterial : null;
            if (m && (m.shader.name.Contains("Distortion") || m.name.Contains("Lens") || m.name.Contains("Flare_Black"))) { r.enabled = false; ps.Stop(); }
            // A recoloured effect borrows another element's art: drop its themed glyphs (Sound: notes, emblem, pentacle).
            else if (m && tint.HasValue && (m.name.Contains("Notes") || m.name.Contains("Emblem") || m.name.Contains("Pentacle") || m.name.Contains("Black"))) { r.enabled = false; ps.Stop(); }
        }
        if (tint.HasValue) Tint(go, tint.Value);
        if (life > 0) Object.Destroy(go, life);
        return go;
    }

    /// <summary>Recolour every particle system: keep brightness and alpha, replace hue with <paramref name="tint"/>.</summary>
    public static void Tint(GameObject go, Color tint) {
        foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true)) {
            var main = ps.main;
            main.startColor = TintGradient(main.startColor, tint);
            var col = ps.colorOverLifetime; if (col.enabled) col.color = TintGradient(col.color, tint);
            var trails = ps.trails; if (trails.enabled) trails.colorOverTrail = TintGradient(trails.colorOverTrail, tint);
        }
    }
    static Color TintColor(Color c, Color tint) {
        float l = Mathf.Max(c.r, Mathf.Max(c.g, c.b));   // keep HDR intensity
        return new Color(tint.r * l, tint.g * l, tint.b * l, c.a);
    }
    static Gradient TintGradient(Gradient g, Color tint) {
        if (g == null) return null;
        var keys = g.colorKeys;
        for (int i = 0; i < keys.Length; i++) keys[i].color = TintColor(keys[i].color, tint);
        var n = new Gradient { mode = g.mode }; n.SetKeys(keys, g.alphaKeys); return n;
    }
    static ParticleSystem.MinMaxGradient TintGradient(ParticleSystem.MinMaxGradient m, Color tint) {
        switch (m.mode) {
            case ParticleSystemGradientMode.Color: return new ParticleSystem.MinMaxGradient(TintColor(m.color, tint));
            case ParticleSystemGradientMode.TwoColors: return new ParticleSystem.MinMaxGradient(TintColor(m.colorMin, tint), TintColor(m.colorMax, tint));
            case ParticleSystemGradientMode.Gradient: return new ParticleSystem.MinMaxGradient(TintGradient(m.gradient, tint));
            case ParticleSystemGradientMode.TwoGradients: return new ParticleSystem.MinMaxGradient(TintGradient(m.gradientMin, tint), TintGradient(m.gradientMax, tint));
            case ParticleSystemGradientMode.RandomColor: return new ParticleSystem.MinMaxGradient(TintGradient(m.gradient, tint)) { mode = ParticleSystemGradientMode.RandomColor };
        }
        return m;
    }

    /// <summary>Stop emitting (trails fade out) and destroy after <paramref name="delay"/>.</summary>
    public static void Release(GameObject go, float delay) {
        if (!go) return;
        foreach (var ps in go.GetComponentsInChildren<ParticleSystem>()) ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        foreach (var a in go.GetComponentsInChildren<AudioSource>()) a.Stop();
        go.transform.SetParent(null, true);
        Object.Destroy(go, delay);
    }

    public static float EaseOutBack(float t) { const float c = 1.70158f; t -= 1; return 1 + (c + 1) * t * t * t + c * t * t; }
    public static float EaseOutCubic(float t) { t = 1 - t; return 1 - t * t * t; }
}
