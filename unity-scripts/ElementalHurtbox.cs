using UnityEngine;

public enum BattleSide { Player, Enemy }

// Trigger capsule on a duelist; projectiles of the other side damage it on contact.
public class ElementalHurtbox : MonoBehaviour {
    public BattleSide side;
    public CapsuleCollider Capsule { get; private set; }
    public Vector3 Center => transform.TransformPoint(Capsule ? Capsule.center : Vector3.up);

    public static ElementalHurtbox Add(GameObject body, BattleSide side, float height) {
        var h = body.AddComponent<ElementalHurtbox>(); h.side = side;
        var c = body.AddComponent<CapsuleCollider>();
        float scale = Mathf.Max(.01f, body.transform.lossyScale.y);
        c.isTrigger = true; c.direction = 1;
        c.height = height / scale; c.radius = .38f / scale; c.center = new Vector3(0, height * .55f / scale, 0);
        h.Capsule = c;
        return h;
    }
}
