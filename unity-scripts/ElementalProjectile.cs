using System;
using UnityEngine;

// An elemental bolt flying from its caster to the opposing duelist along a shallow arc.
// Each frame it sweeps a sphere along its path and stops at the first wall or hurtbox of the other side.
public class ElementalProjectile : MonoBehaviour {
    public string element;
    public BattleSide owner;
    public float radius = .28f;
    [Tooltip("Fired back by a countering wall.")]
    public bool reflected;
    /// <summary>Raised once on impact: the projectile, the wall it struck (or null), the hurtbox it struck (or null).</summary>
    public event Action<ElementalProjectile, ElementalWall, ElementalHurtbox> Impact;

    GameObject visual;
    Vector3 start;
    Func<Vector3> target;
    float speed, arc, travelled, length;
    bool done;
    static readonly RaycastHit[] hits = new RaycastHit[16];

    public static ElementalProjectile Launch(string element, BattleSide owner, Vector3 from, Func<Vector3> target,
                                            float speed, GameObject visual, float arc = .35f) {
        var go = new GameObject($"Projectile {owner} {element}");
        go.transform.position = from;
        var p = go.AddComponent<ElementalProjectile>();
        p.element = element; p.owner = owner; p.start = from; p.target = target; p.speed = speed; p.arc = arc;
        p.length = Mathf.Max(.1f, Vector3.Distance(from, target()));
        p.visual = visual;
        if (visual) { visual.transform.SetParent(go.transform, true); visual.transform.localPosition = Vector3.zero; }
        p.Face(target() - from);
        return p;
    }

    void Face(Vector3 dir) { if (dir.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(dir); }

    void Update() {
        if (done) return;
        Vector3 end = target();
        length = Mathf.Max(.1f, Vector3.Distance(start, end));
        travelled += speed * Time.deltaTime;
        float t = Mathf.Clamp01(travelled / length);
        Vector3 next = Vector3.Lerp(start, end, t) + Vector3.up * arc * Mathf.Sin(t * Mathf.PI);
        Vector3 prev = transform.position, step = next - prev;
        if (step.sqrMagnitude > 1e-6f) {
            int n = Physics.SphereCastNonAlloc(prev, radius, step.normalized, hits, step.magnitude, ~0, QueryTriggerInteraction.Collide);
            float best = float.MaxValue; ElementalWall wall = null; ElementalHurtbox body = null;
            for (int i = 0; i < n; i++) {
                var w = hits[i].collider.GetComponentInParent<ElementalWall>();
                if (w && w.owner != owner && w.Solid && hits[i].distance < best) { best = hits[i].distance; wall = w; body = null; continue; }
                var h = hits[i].collider.GetComponent<ElementalHurtbox>();
                if (h && h.side != owner && hits[i].distance < best) { best = hits[i].distance; body = h; wall = null; }
            }
            if (wall || body) { transform.position = prev + step.normalized * best; Hit(wall, body); return; }
            Face(step);
            transform.position = next;
        }
        if (t >= 1) Hit(null, null);   // reached the aim point without a collider in the way (target gone)
    }

    void Hit(ElementalWall wall, ElementalHurtbox body) {
        if (done) return;
        done = true;
        Impact?.Invoke(this, wall, body);
        if (visual) ElementalFx.Release(visual, 1.5f);
        Destroy(gameObject);
    }
}
