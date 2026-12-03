using UnityEngine;

// Element cycle: each element beats the next one.  WATER > FIRE > AIR > EARTH > WATER
//   water douses fire, fire consumes air, wind erodes earth, earth dams water.
public static class ElementRules {
    public static readonly string[] All = { "FIRE", "WATER", "EARTH", "AIR" };
    public static readonly string[] Cycle = { "WATER", "FIRE", "AIR", "EARTH" };

    public static int Index(string element) {
        switch (element) { case "FIRE": return 0; case "WATER": return 1; case "EARTH": return 2; case "AIR": return 3; }
        return -1;
    }
    /// <summary>The element that <paramref name="element"/> beats.</summary>
    public static string Prey(string element) {
        int i = System.Array.IndexOf(Cycle, element);
        return i < 0 ? null : Cycle[(i + 1) % Cycle.Length];
    }
    /// <summary>The element that beats <paramref name="element"/>.</summary>
    public static string Counter(string element) {
        int i = System.Array.IndexOf(Cycle, element);
        return i < 0 ? null : Cycle[(i + Cycle.Length - 1) % Cycle.Length];
    }
    public static bool Beats(string a, string b) => a != null && Prey(a) == b;

    /// <summary>Damage multiplier of an attack against a target attuned to <paramref name="defender"/>.</summary>
    public static float Multiplier(string attack, string defender) =>
        Beats(attack, defender) ? 1.5f : Beats(defender, attack) ? 0.5f : 1f;

    public static Color Color(string element) {
        switch (element) {
            case "FIRE": return new Color(1f, .48f, .24f);
            case "WATER": return new Color(.25f, .66f, 1f);
            case "EARTH": return new Color(.84f, .64f, .31f);
            case "AIR": return new Color(.74f, .95f, .89f);
        }
        return UnityEngine.Color.white;
    }
    public static string Hex(string element) => ColorUtility.ToHtmlStringRGB(Color(element));
    /// <summary>Korean display name; the ids stay English because they are the UDP protocol values.</summary>
    public static string Name(string element) {
        switch (element) { case "FIRE": return "불"; case "WATER": return "물"; case "EARTH": return "땅"; case "AIR": return "바람"; }
        return element;
    }
    public static string Tag(string element) => $"<color=#{Hex(element)}>{Name(element)}</color>";
}
