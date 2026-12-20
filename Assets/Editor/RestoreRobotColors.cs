#if UNITY_EDITOR
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Poner en Assets/Editor/RestoreRobotColors.cs
// Uso: seleccionar el/los .prefab del robot en el Project y ejecutar
//      Tools > Color Restoration > Restore robot colors (selected prefab)
//
// - Detecta SOLO todos los .fbx de los que depende el prefab (1 o varios).
// - Mapa malla -> materiales a partir de esos FBX.
// - En cada MeshRenderer del prefab reemplaza SOLO los slots vacios, que apuntan a un FBX,
//   o con shader roto / incompatible con el pipeline. Los .mat propios que funcionan no se tocan.
// - Si el material que trae el FBX tampoco sirve en tu pipeline (rosa), crea un .mat nuevo con
//   el shader correcto del pipeline activo y el color (del nombre R_G_B o del color del material)
//   en <carpeta del prefab>/RestoredMaterials.
// - Respaldo automatico: <prefab>_backup.prefab
public static class RestoreRobotColors
{
    enum RP { BuiltIn, URP, HDRP }

    static RP Pipeline()
    {
        var rp = GraphicsSettings.currentRenderPipeline;
        if (rp == null) return RP.BuiltIn;
        return rp.GetType().Name.Contains("HD") ? RP.HDRP : RP.URP;
    }

    static Shader PipelineShader(RP p)
    {
        Shader s = null;
        if (p == RP.URP) s = Shader.Find("Universal Render Pipeline/Lit");
        else if (p == RP.HDRP) s = Shader.Find("HDRP/Lit");
        return s != null ? s : Shader.Find("Standard");
    }

    static bool Bad(Material m, RP p)
    {
        if (m == null || m.shader == null || !m.shader.isSupported) return true;
        string n = m.shader.name;
        if (n.StartsWith("Hidden/InternalError")) return true;
        switch (p)
        {
            case RP.BuiltIn:
                return n.StartsWith("Universal Render Pipeline") || n.StartsWith("HDRP/");
            case RP.URP:
                return n == "Standard" || n.StartsWith("Legacy Shaders/") ||
                       n.StartsWith("Autodesk Interactive") || n.StartsWith("HDRP/");
            default:
                return n == "Standard" || n.StartsWith("Legacy Shaders/") ||
                       n.StartsWith("Universal Render Pipeline");
        }
    }

    static bool TryNameColor(string name, out Color c)
    {
        c = Color.gray;
        var parts = name.Split('_');
        if (parts.Length >= 3 &&
            float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var r) &&
            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var g) &&
            float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var b))
        {
            c = new Color(r, g, b, 1f);
            return true;
        }
        return false;
    }

    static Color ColorOf(Material m)
    {
        if (TryNameColor(m.name, out var c)) return c;
        if (m.HasProperty("_BaseColor")) return m.GetColor("_BaseColor");
        if (m.HasProperty("_Color")) return m.GetColor("_Color");
        return Color.gray;
    }

    static string Sanitize(string s)
    {
        foreach (var ch in Path.GetInvalidFileNameChars()) s = s.Replace(ch, '_');
        return s;
    }

    [MenuItem("Tools/Color Restoration/Restore robot colors (selected prefab)")]
    static void Run()
    {
        var prefabs = Selection.objects.Select(AssetDatabase.GetAssetPath)
            .Where(p => p.EndsWith(".prefab")).Distinct().ToList();
        if (prefabs.Count == 0)
        {
            EditorUtility.DisplayDialog("Color Restoration", "Selecciona uno o mas .prefab en el Project.", "OK");
            return;
        }
        foreach (var p in prefabs) Process(p);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    static void Process(string prefabPath)
    {
        var rp = Pipeline();
        var shader = PipelineShader(rp);

        var fbxPaths = AssetDatabase.GetDependencies(prefabPath, false)
            .Where(d => d.ToLower().EndsWith(".fbx")).ToList();
        var fbxSet = new HashSet<string>(fbxPaths);
        if (fbxPaths.Count == 0) { Debug.LogWarning("[Color Restoration] " + prefabPath + ": no depende de ningun FBX."); return; }

        // malla -> materiales del FBX
        var meshMats = new Dictionary<Mesh, Material[]>();
        foreach (var path in fbxPaths)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (root == null) continue;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var r = mf.GetComponent<MeshRenderer>();
                if (mf.sharedMesh != null && r != null && !meshMats.ContainsKey(mf.sharedMesh))
                    meshMats[mf.sharedMesh] = r.sharedMaterials;
            }
            foreach (var sk in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (sk.sharedMesh != null && !meshMats.ContainsKey(sk.sharedMesh))
                    meshMats[sk.sharedMesh] = sk.sharedMaterials;
        }

        // respaldo
        string backup = prefabPath.Replace(".prefab", "_backup.prefab");
        if (AssetDatabase.LoadAssetAtPath<Object>(backup) == null) AssetDatabase.CopyAsset(prefabPath, backup);

        // carpeta de materiales restaurados
        string dir = Path.GetDirectoryName(prefabPath).Replace('\\', '/');
        string folder = dir + "/RestoredMaterials";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(dir, "RestoredMaterials");

        var cache = new Dictionary<string, Material>();
        int created = 0, slotsFixed = 0, renderers = 0, noMatch = 0, keptOwn = 0, rebuilt = 0;

        Material Restored(Material src)
        {
            var col = ColorOf(src);
            string key = Sanitize(src.name);
            if (!TryNameColor(src.name, out _)) key += "_" + ColorUtility.ToHtmlStringRGB(col);
            if (cache.TryGetValue(key, out var hit)) return hit;
            string path = folder + "/" + key + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); created++; }
            else m.shader = shader;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
            if (m.HasProperty("_Color")) m.SetColor("_Color", col);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.4f);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.4f);
            EditorUtility.SetDirty(m);
            cache[key] = m;
            return m;
        }

        var contents = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            foreach (var mf in contents.GetComponentsInChildren<MeshFilter>(true))
            {
                var r = mf.GetComponent<MeshRenderer>();
                if (r == null || mf.sharedMesh == null) continue;
                if (!meshMats.TryGetValue(mf.sharedMesh, out var src)) { noMatch++; continue; }

                var cur = r.sharedMaterials;
                var res = new Material[src.Length];
                bool changed = cur.Length != src.Length;
                for (int i = 0; i < src.Length; i++)
                {
                    Material c = i < cur.Length ? cur[i] : null;
                    bool fromFbx = c != null && fbxSet.Contains(AssetDatabase.GetAssetPath(c));
                    if (c != null && !fromFbx && !Bad(c, rp)) { res[i] = c; keptOwn++; continue; }

                    Material s = src[i];
                    if (s != null && !Bad(s, rp)) res[i] = s;
                    else if (s != null) { res[i] = Restored(s); rebuilt++; }
                    else res[i] = c;

                    if (res[i] != c) { changed = true; slotsFixed++; }
                }
                if (changed) { r.sharedMaterials = res; renderers++; }
            }
            PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(contents); }

        Debug.Log("[Color Restoration] " + Path.GetFileName(prefabPath) + " | pipeline: " + rp + " | shader: " + shader.name +
                  " | FBX: " + fbxPaths.Count + " | renderers actualizados: " + renderers +
                  " | slots corregidos: " + slotsFixed + " (de FBX con shader malo -> .mat nuevos: " + rebuilt +
                  ", creados: " + created + ") | .mat propios intactos: " + keptOwn +
                  " | mallas sin match: " + noMatch + " | respaldo: " + backup);
    }
}
#endif