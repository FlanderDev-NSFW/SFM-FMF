using System;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace FMF.Links
{
    /// <summary>
    /// Materials in the game's look (UnityChan toon shader, as her clothes and the handcuffs): metal is a copy of the handcuffs'
    /// material (<c>tejyou*</c>) made plain light steel, as NippleTether's chains; others the toon shader in one colour. Falls back
    /// to Standard if the toon shader is missing.
    /// </summary>
    internal static class Toon
    {
        private static Material _cuffs;
        private static bool _looked;

        /// <param name="outline">the outline's width as a share of the handcuffs' (thin parts: small, or they look black)</param>
        public static Material Metal(string name, float outline = 0.35f)
        {
            var source = Cuffs();
            var mat = source != null ? new Material(source) : New();
            var c = new Color(0.50f, 0.52f, 0.56f, 1f);
            Colour(mat, name, c, 0.15f, outline);
            // The handcuffs' metal matcap is added on top at 1.5 - white on light steel; half of it keeps a steel shine.
            Set(mat, "_MatCapColor", new Color(0.75f, 0.75f, 0.78f, 1f));
            Set(mat, "_RimLight", 1f);
            Set(mat, "_RimLightColor", Color.white);
            Set(mat, "_RimLight_Power", 0.25f);
            return mat;
        }

        public static Material Plain(string name, Color c, float highlight, float outline = 0.35f)
        {
            var mat = New();
            Colour(mat, name, c, highlight, outline);
            Set(mat, "_RimLight", 0f);
            return mat;
        }

        private static Material New()
        {
            Shader shader = Shader.Find("UnityChanToonShader/Toon_DoubleShadeWithFeather");
            if (shader == null) shader = Shader.Find("Standard");
            return new Material(shader);
        }

        private static void Colour(Material mat, string name, Color c, float highlight, float outline)
        {
            mat.name = name;
            mat.hideFlags = HideFlags.DontUnloadUnusedAsset;
            foreach (string tex in new[] { "_MainTex", "_BaseMap", "_1st_ShadeMap", "_2nd_ShadeMap" })
                if (mat.HasProperty(tex)) mat.SetTexture(tex, Texture2D.whiteTexture);
            Set(mat, "_BaseColor", c);
            Set(mat, "_Color", c);
            Set(mat, "_1st_ShadeColor", new Color(c.r * 0.75f, c.g * 0.75f, c.b * 0.75f, 1f));
            Set(mat, "_2nd_ShadeColor", new Color(c.r * 0.5f, c.g * 0.5f, c.b * 0.5f, 1f));
            Set(mat, "_HighColor", new Color(0.45f, 0.45f, 0.45f, 1f));
            Set(mat, "_HighColor_Power", highlight);
            if (mat.HasProperty("_Outline_Width")) mat.SetFloat("_Outline_Width", mat.GetFloat("_Outline_Width") * outline);
            if (outline < 0.2f) Set(mat, "_Outline_Color", new Color(c.r * 0.55f, c.g * 0.55f, c.b * 0.55f, 1f)); // thin parts
        }

        private static Material Cuffs()
        {
            if (_looked) return _cuffs;
            _looked = true;
            try
            {
                foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Material>()))
                {
                    var m = o.TryCast<Material>();
                    if (m != null && m.name != null && m.name.StartsWith("tejyou", StringComparison.Ordinal)) { _cuffs = m; break; }
                }
            }
            catch (Exception e) { Plugin.Logger.LogWarning("links: handcuff material lookup failed: " + e.Message); }
            if (_cuffs == null) Plugin.Logger.LogWarning("links: handcuff material not found; metal uses the plain toon shader");
            return _cuffs;
        }

        private static void Set(Material m, string name, float v) { if (m.HasProperty(name)) m.SetFloat(name, v); }
        private static void Set(Material m, string name, Color v) { if (m.HasProperty(name)) m.SetColor(name, v); }
    }
}
