#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Places the 1:1 duel (same player/enemy as the demo scene) inside a copy of Polytope's Environment_Free,
// with INab Character Effects for elemental attacks and defenses.
public static class CreateEnvironmentScene {
    const string Source = "Assets/Polytope Studio/Lowpoly_Demos/Environment_Free/Environment_Free.unity";
    const string Target = "Assets/Scenes/ElementalEnvironment.unity";
    // East bank meadow past the wooden bridge, looking east toward the fenced orchard (picked from camera previews).
    static readonly Vector3 ArenaOrigin = new Vector3(37f, 0f, 69.5f);
    const float ArenaYaw = 90f;

    [MenuItem("Tools/Elemental Bender/Create Environment Scene")]
    public static void Create() {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EnableMeshReadWrite("Assets/X Bot.fbx");
        EnableMeshReadWrite("Assets/Y Bot.fbx");

        System.IO.Directory.CreateDirectory("Assets/Scenes");
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Target)) AssetDatabase.DeleteAsset(Target);
        if (!AssetDatabase.CopyAsset(Source, Target)) { Debug.LogError("Could not copy " + Source); return; }
        var scene = EditorSceneManager.OpenScene(Target, OpenSceneMode.Single);

        // The demo's first-person walker owns the main camera; the duel uses its own fixed camera.
        foreach (var root in scene.GetRootGameObjects())
            if (root.GetComponent<CharacterController>()) root.SetActive(false);

        var demo = new GameObject("Elemental Bender", typeof(ElementalReceiver), typeof(ElementalArena), typeof(ElementalVfx));
        demo.transform.SetPositionAndRotation(Grounded(ArenaOrigin), Quaternion.Euler(0, ArenaYaw, 0));
        var arena = demo.GetComponent<ElementalArena>();
        arena.playerModelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ElementalBender/Characters/YBot.prefab");
        arena.enemyModelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ElementalBender/Characters/XBot.prefab");
        arena.buildStage = false;

        var vfx = demo.GetComponent<ElementalVfx>();
        GameObject P(string key) => AssetDatabase.LoadAssetAtPath<GameObject>(ElementalVfx.DefaultPrefabPath(key));
        vfx.fireAttack = P("FIRE ATTACK");   vfx.fireDefend = P("FIRE DEFEND");
        vfx.waterAttack = P("WATER ATTACK"); vfx.waterDefend = P("WATER DEFEND");
        vfx.earthAttack = P("EARTH ATTACK"); vfx.earthDefend = P("EARTH DEFEND");
        vfx.airAttack = P("AIR ATTACK");     vfx.airDefend = P("AIR DEFEND");
        foreach (var key in ElementalVfx.DefaultPrefabs.Keys)
            if (!P(key)) Debug.LogWarning("[Elemental Bender] Missing INab prefab: " + ElementalVfx.DefaultPrefabPath(key));
        AssignMagic(vfx);
        SunsetLighting.Apply();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        // Environment scene first; keep the plain demo scene available.
        var scenes = new System.Collections.Generic.List<EditorBuildSettingsScene> { new EditorBuildSettingsScene(Target, true) };
        foreach (var s in EditorBuildSettings.scenes) if (s.path != Target) scenes.Add(s);
        EditorBuildSettings.scenes = scenes.ToArray();
        Selection.activeGameObject = demo;
        Debug.Log("[Elemental Bender] Created " + Target);
    }

    /// <summary>Vefects bolts (cast / projectile / hit) and the EARTH wall's standing stone, serialized so builds have them.</summary>
    public static void AssignMagic(ElementalVfx vfx) {
        GameObject L(string path) {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!go) Debug.LogWarning("[Elemental Bender] Missing prefab: " + path);
            return go;
        }
        vfx.castPrefabs = new GameObject[4]; vfx.projectilePrefabs = new GameObject[4]; vfx.hitPrefabs = new GameObject[4];
        for (int i = 0; i < 4; i++) {
            vfx.castPrefabs[i] = L(ElementalVfx.MagicPath(i, "Cast"));
            vfx.projectilePrefabs[i] = L(ElementalVfx.MagicPath(i, "Projectile"));
            vfx.hitPrefabs[i] = L(ElementalVfx.MagicPath(i, "Hit"));
        }
        vfx.rockPrefab = L(ElementalVfx.RockPath);
        EditorUtility.SetDirty(vfx);
    }

    static Vector3 Grounded(Vector3 p) {
        foreach (var hit in Physics.RaycastAll(p + Vector3.up * 80, Vector3.down, 200))
            if (hit.collider is TerrainCollider) return hit.point;
        return p;
    }

    // INab effects sample the character surface on the CPU, which needs a readable mesh.
    static void EnableMeshReadWrite(string modelPath) {
        if (AssetImporter.GetAtPath(modelPath) is ModelImporter importer && !importer.isReadable) {
            importer.isReadable = true;
            importer.SaveAndReimport();
        }
    }
}
#endif
