using System.IO;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class BombardImpactPrefabCreator
{
    private const string PrefabPath = "Assets/Prefabs/FX/BombardImpactParticles.prefab";
    private const string RoundShotPath = "Assets/Resources/Weapons/RoundShot.asset";

    static BombardImpactPrefabCreator()
    {
        EditorApplication.delayCall += EnsurePrefabExists;
    }

    [MenuItem("Tools/FX/Create Bombard Impact Particles")]
    public static void CreatePrefabMenu()
    {
        CreateOrUpdatePrefab();
    }

    private static void EnsurePrefabExists()
    {
        if (File.Exists(PrefabPath))
        {
            return;
        }

        CreateOrUpdatePrefab();
    }

    private static void CreateOrUpdatePrefab()
    {
        string folder = Path.GetDirectoryName(PrefabPath);
        if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
        {
            Directory.CreateDirectory(folder);
        }

        GameObject go = new GameObject("BombardImpactParticles");
        try
        {
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ParticleSystemRenderer psRenderer = go.GetComponent<ParticleSystemRenderer>();
            if (psRenderer != null)
            {
                Shader spriteShader = Shader.Find("Sprites/Default");
                if (spriteShader != null)
                {
                    psRenderer.sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Particle.mat");
                    if (psRenderer.sharedMaterial == null)
                    {
                        psRenderer.sharedMaterial = new Material(spriteShader);
                    }
                }
                psRenderer.sortingOrder = 20;
            }

            var main = ps.main;
            main.duration = 0.5f;
            main.loop = false;
            main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 3.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.32f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.55f, 0.42f, 0.28f, 1f),
                new Color(0.95f, 0.65f, 0.25f, 1f));
            main.gravityModifier = 0.8f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.stopAction = ParticleSystemStopAction.Destroy;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 24) });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.35f;

            var sizeOverLifetime = ps.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            AnimationCurve curve = new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(1f, 0f));
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, curve);

            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(go, PrefabPath);
            ParticleSystem savedPs = savedPrefab != null ? savedPrefab.GetComponent<ParticleSystem>() : null;

            Projectile roundShot = AssetDatabase.LoadAssetAtPath<Projectile>(RoundShotPath);
            if (roundShot != null && savedPs != null)
            {
                SerializedObject so = new SerializedObject(roundShot);
                SerializedProperty prop = so.FindProperty("impactParticlesPrefab");
                if (prop != null)
                {
                    prop.objectReferenceValue = savedPs;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(roundShot);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }
}
