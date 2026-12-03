#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Late-afternoon sunset for the open scene: a low warm sun from the front-left of the duel camera,
// a procedural sky whose horizon glows around that sun, warm haze and dusk ambient light.
public static class SunsetLighting {
    const string SkyPath = "Assets/ElementalBender/Sunset Sky.mat";

    [MenuItem("Tools/Elemental Bender/Apply Sunset Lighting")]
    public static void Apply() {
        var arena = Object.FindAnyObjectByType<ElementalArena>();
        // The duel camera looks along the arena's +Z; the sun sits low ahead and to the left of it.
        float yaw = (arena ? arena.transform.eulerAngles.y : 0) + 180 + 40;

        Light sun = RenderSettings.sun;
        if (!sun) foreach (var l in Object.FindObjectsByType<Light>()) if (l.type == LightType.Directional) { sun = l; break; }
        if (!sun) { sun = new GameObject("Directional Light").AddComponent<Light>(); sun.type = LightType.Directional; }
        Undo.RecordObject(sun, "Sunset"); Undo.RecordObject(sun.transform, "Sunset");
        sun.transform.rotation = Quaternion.Euler(9, yaw, 0);
        sun.useColorTemperature = false;
        sun.color = new Color(1f, .62f, .36f);
        sun.intensity = 1.55f;
        sun.shadows = LightShadows.Soft; sun.shadowStrength = .85f;

        var sky = AssetDatabase.LoadAssetAtPath<Material>(SkyPath);
        if (!sky) { sky = new Material(Shader.Find("Skybox/Procedural")); AssetDatabase.CreateAsset(sky, SkyPath); }
        sky.SetFloat("_SunDisk", 2);              // high quality disk
        sky.SetFloat("_SunSize", .06f);
        sky.SetFloat("_SunSizeConvergence", 4);
        sky.SetFloat("_AtmosphereThickness", 1.55f);
        sky.SetColor("_SkyTint", new Color(.62f, .5f, .62f));
        sky.SetColor("_GroundColor", new Color(.3f, .22f, .2f));
        sky.SetFloat("_Exposure", 1.15f);
        EditorUtility.SetDirty(sky);

        RenderSettings.skybox = sky;
        RenderSettings.sun = sun;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(.52f, .44f, .55f);
        RenderSettings.ambientEquatorColor = new Color(.62f, .43f, .34f);
        RenderSettings.ambientGroundColor = new Color(.18f, .14f, .13f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(.86f, .6f, .47f);
        RenderSettings.fogStartDistance = 18; RenderSettings.fogEndDistance = 220;
        RenderSettings.reflectionIntensity = .8f;
        DynamicGI.UpdateEnvironment();

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        Debug.Log("[Elemental Bender] Sunset lighting applied to " + EditorSceneManager.GetActiveScene().path);
    }
}
#endif
