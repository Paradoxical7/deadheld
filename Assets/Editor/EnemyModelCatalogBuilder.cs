using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Builds Assets/Resources/Enemies/EnemyModelCatalog.asset from Assets/Models/Enemies/<role>_stage<1-3>.fbx
// (guard_stage1.fbx ... engineer_stage3.fbx). Runs by itself when the catalog is missing, or from
// Tools > Enemies > Build Enemy Model Catalog (also use it after adding or renaming models).
public static class EnemyModelCatalogBuilder
{
    const string FbxDir = "Assets/Models/Enemies";
    const string Folder = "Assets/Resources/Enemies";
    public const string CatalogPath = Folder + "/EnemyModelCatalog.asset";
    static bool building;

    [MenuItem("Tools/Enemies/Build Enemy Model Catalog")]
    static void BuildFromMenu() { Build(); }

    [InitializeOnLoadMethod]
    static void BuildIfMissing()
    {
        EditorApplication.delayCall += () =>
        {
            if (AssetDatabase.LoadAssetAtPath<EnemyModelCatalog>(CatalogPath) == null) Build();
        };
    }

    internal static void Build()
    {
        if (building) return;
        building = true;
        try
        {
            List<EnemyModelCatalog.Entry> entries = new List<EnemyModelCatalog.Entry>();
            foreach (EnemyIdentity.EnemyRole role in Enum.GetValues(typeof(EnemyIdentity.EnemyRole)))
            {
                foreach (EnemyIdentity.EnemyStage stage in Enum.GetValues(typeof(EnemyIdentity.EnemyStage)))
                {
                    string path = FbxDir + "/" + role.ToString().ToLower() + "_stage" + ((int)stage + 1) + ".fbx";
                    GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (model == null) continue;
                    entries.Add(new EnemyModelCatalog.Entry { role = role, stage = stage, model = model });
                }
            }

            if (entries.Count == 0)
            {
                Debug.LogWarning("EnemyModelCatalogBuilder: no enemy models found in " + FbxDir + " yet (they may still be importing).");
                return;
            }

            EnemyModelCatalog catalog = AssetDatabase.LoadAssetAtPath<EnemyModelCatalog>(CatalogPath);
            bool isNew = catalog == null;
            if (isNew) catalog = ScriptableObject.CreateInstance<EnemyModelCatalog>();
            catalog.entries = entries.ToArray();

            if (isNew)
            {
                EnsureFolder("Assets/Resources");
                EnsureFolder(Folder);
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            else
            {
                EditorUtility.SetDirty(catalog);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("EnemyModelCatalogBuilder: catalog has " + entries.Count + " models (" + CatalogPath + ")");
        }
        finally
        {
            building = false;
        }
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}

// If the catalog is missing when the enemy FBXs finish importing, build it then.
class EnemyModelCatalogWatcher : AssetPostprocessor
{
    static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
    {
        if (imported.Any(p => p.StartsWith("Assets/Models/Enemies/") && p.EndsWith(".fbx")))
        {
            EditorApplication.delayCall += () =>
            {
                if (AssetDatabase.LoadAssetAtPath<EnemyModelCatalog>(EnemyModelCatalogBuilder.CatalogPath) == null)
                    EnemyModelCatalogBuilder.Build();
            };
        }
    }
}
