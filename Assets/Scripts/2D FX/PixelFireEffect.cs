using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Self-contained 3-layer pixel-art fire particle effect (flames, embers, and smoke)
/// designed for pillaging buildings and destructible objects in isometric 2D.
/// </summary>
public class PixelFireEffect : MonoBehaviour
{
    [Header("Fire Configuration")]
    [SerializeField] private float intensity = 1f;
    [SerializeField] private float footprintRadius = 0.45f;
    [SerializeField] private bool playOnAwake = true;
    [SerializeField] private string sortingLayerName = "Wall";
    [SerializeField] private int sortingOrder = 50;

    [Header("Pixel Styling")]
    [SerializeField] private int flameTextureSize = 8;

    [Header("Dynamic Fire Light")]
    [SerializeField] private bool enableFireLight = true;
    [SerializeField] private Color fireLightColor = new Color(1f, 0.54f, 0.18f, 1f);
    [SerializeField] private float fireLightBaseIntensity = 1.15f;
    [SerializeField] private float fireLightRadius = 4.2f;

    private const int MaxActiveFireLights = 12;
    private static readonly HashSet<PixelFireEffect> activeFireLights = new HashSet<PixelFireEffect>();

    private ParticleSystem flameSystem;
    private ParticleSystem emberSystem;
    private ParticleSystem smokeSystem;
    private Light2D fireLight;
    private float flickerSeed;
    private Material sharedParticleMaterial;
    private Texture2D flameTexture;
    private Texture2D emberTexture;
    private Texture2D smokeTexture;
    private bool initialized;
    private float stopTimer = -1f;

    private void Awake()
    {
        EnsureInitialized();
        if (playOnAwake)
        {
            PlayFire();
        }
        else
        {
            StopFire(true);
        }
    }

    private void Update()
    {
        if (fireLight != null && fireLight.enabled)
        {
            float flicker = Mathf.PerlinNoise(flickerSeed, Time.time * 8.5f);
            float targetIntensity = fireLightBaseIntensity * Mathf.Clamp(intensity, 0.5f, 2.5f) * Mathf.Lerp(0.82f, 1.18f, flicker);
            fireLight.intensity = targetIntensity;
        }

        if (stopTimer > 0f)
        {
            stopTimer -= Time.deltaTime;
            if (stopTimer <= 0f)
            {
                stopTimer = -1f;
                StopFire(false);
            }
        }
    }

    private void OnDestroy()
    {
        activeFireLights.Remove(this);
        if (sharedParticleMaterial != null) Destroy(sharedParticleMaterial);
        if (flameTexture != null) Destroy(flameTexture);
        if (emberTexture != null) Destroy(emberTexture);
        if (smokeTexture != null) Destroy(smokeTexture);
    }

    /// <summary>
    /// Spawns a ready-to-use PixelFireEffect at a world position for pillaging or destruction.
    /// </summary>
    public static PixelFireEffect SpawnAt(Vector3 worldPosition, float fireIntensity = 1f, float durationSeconds = -1f, Transform parent = null, float radius = 0.45f)
    {
        GameObject go = new GameObject("PixelFireEffect");
        if (parent != null) go.transform.SetParent(parent, true);
        go.transform.position = worldPosition;

        PixelFireEffect effect = go.AddComponent<PixelFireEffect>();
        effect.SetFootprintRadius(radius);
        effect.SetIntensity(fireIntensity);
        effect.PlayFire(durationSeconds);
        return effect;
    }

    /// <summary>
    /// Starts or restarts the fire, embers, and smoke emission. Pass durationSeconds > 0 to auto-extinguish.
    /// </summary>
    public void PlayFire(float durationSeconds = -1f)
    {
        EnsureInitialized();
        stopTimer = durationSeconds > 0f ? durationSeconds : -1f;

        flameSystem?.Play();
        emberSystem?.Play();
        smokeSystem?.Play();

        if (fireLight != null && enableFireLight && activeFireLights.Count < MaxActiveFireLights)
        {
            activeFireLights.Add(this);
            fireLight.enabled = true;
        }
    }

    /// <summary>
    /// Stops emitting new fire particles. If immediate is true, clears active particles as well.
    /// </summary>
    public void StopFire(bool immediate = false)
    {
        stopTimer = -1f;
        ParticleSystemStopBehavior behavior = immediate
            ? ParticleSystemStopBehavior.StopEmittingAndClear
            : ParticleSystemStopBehavior.StopEmitting;

        flameSystem?.Stop(true, behavior);
        emberSystem?.Stop(true, behavior);
        smokeSystem?.Stop(true, behavior);

        activeFireLights.Remove(this);
        if (fireLight != null)
        {
            fireLight.enabled = false;
        }
    }

    /// <summary>
    /// Adjusts emission rates and spread for small props vs. large city buildings.
    /// </summary>
    public void SetFootprintRadius(float newRadius)
    {
        footprintRadius = Mathf.Max(0.2f, newRadius);
        if (!initialized) return;

        if (flameSystem != null)
        {
            var shape = flameSystem.shape;
            shape.scale = new Vector3(footprintRadius * 2f, footprintRadius * 0.6f, 0.05f);
        }
        if (emberSystem != null)
        {
            var shape = emberSystem.shape;
            shape.scale = new Vector3(footprintRadius * 1.8f, footprintRadius * 0.5f, 0.05f);
        }
        if (smokeSystem != null)
        {
            var shape = smokeSystem.shape;
            shape.scale = new Vector3(footprintRadius * 1.6f, footprintRadius * 0.4f, 0.05f);
        }
    }

    public void SetIntensity(float newIntensity)
    {
        intensity = Mathf.Max(0.1f, newIntensity);
        if (!initialized) return;

        ApplyEmissionRates();
    }

    public void EnsureInitialized()
    {
        if (initialized) return;
        initialized = true;

        Shader spriteShader = Shader.Find("Sprites/Default");
        if (spriteShader == null) spriteShader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        sharedParticleMaterial = new Material(spriteShader);

        flameTexture = CreatePixelFlameTexture(Mathf.Max(4, flameTextureSize));
        emberTexture = CreatePixelSquareTexture(2);
        smokeTexture = CreatePixelSmokeTexture(6);

        flameSystem = CreateLayer("PixelFlames", flameTexture, sortingOrder + 1, ConfigureFlameSystem);
        emberSystem = CreateLayer("PixelEmbers", emberTexture, sortingOrder + 2, ConfigureEmberSystem);
        smokeSystem = CreateLayer("PixelSmoke", smokeTexture, sortingOrder, ConfigureSmokeSystem);
        flickerSeed = Random.Range(0f, 100f);

        if (enableFireLight)
        {
            EnsureFireLight();
        }

        ApplyEmissionRates();
    }

    private void EnsureFireLight()
    {
        Transform existing = transform.Find("FireLight2D");
        GameObject lightObj = existing != null ? existing.gameObject : new GameObject("FireLight2D");
        lightObj.transform.SetParent(transform, false);
        lightObj.transform.localPosition = new Vector3(0f, 0.25f, 0f);

        fireLight = lightObj.GetComponent<Light2D>();
        if (fireLight == null) fireLight = lightObj.AddComponent<Light2D>();

        fireLight.lightType = Light2D.LightType.Point;
        fireLight.color = fireLightColor;
        fireLight.intensity = fireLightBaseIntensity;
        fireLight.pointLightInnerRadius = 0.4f;
        fireLight.pointLightOuterRadius = fireLightRadius * Mathf.Clamp(intensity, 0.75f, 2f);
        fireLight.falloffIntensity = 0.65f;
        fireLight.enabled = false;
    }

    private ParticleSystem CreateLayer(string layerName, Texture2D tex, int order, System.Action<ParticleSystem> configure)
    {
        Transform existing = transform.Find(layerName);
        GameObject child = existing != null ? existing.gameObject : new GameObject(layerName);
        child.transform.SetParent(transform, false);
        child.transform.localPosition = Vector3.zero;

        ParticleSystem ps = child.GetComponent<ParticleSystem>();
        if (ps == null) ps = child.AddComponent<ParticleSystem>();

        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        configure(ps);

        ParticleSystemRenderer renderer = child.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        Material mat = new Material(sharedParticleMaterial) { mainTexture = tex };
        renderer.material = mat;
        renderer.sortingLayerName = sortingLayerName;
        renderer.sortingOrder = order;

        return ps;
    }

    private void ConfigureFlameSystem(ParticleSystem ps)
    {
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.55f, 1.15f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.42f);
        main.gravityModifier = -0.15f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 180;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(footprintRadius * 2f, footprintRadius * 0.6f, 0.05f);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.x = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
        vel.y = new ParticleSystem.MinMaxCurve(0.35f, 0.75f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1f, 0.96f, 0.55f), 0f),
                new GradientColorKey(new Color(1f, 0.52f, 0.08f), 0.45f),
                new GradientColorKey(new Color(0.75f, 0.12f, 0.04f), 0.85f),
                new GradientColorKey(new Color(0.3f, 0.06f, 0.04f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.95f, 0.6f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = grad;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.18f));
    }

    private void ConfigureEmberSystem(ParticleSystem ps)
    {
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.7f, 1.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 1.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.11f);
        main.gravityModifier = -0.1f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 100;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(footprintRadius * 1.8f, footprintRadius * 0.5f, 0.05f);

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.45f;
        noise.frequency = 1.6f;

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1f, 0.92f, 0.45f), 0f),
                new GradientColorKey(new Color(1f, 0.42f, 0.05f), 0.7f),
                new GradientColorKey(new Color(0.5f, 0.1f, 0.04f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 0.65f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = grad;
    }

    private void ConfigureSmokeSystem(ParticleSystem ps)
    {
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.0f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.28f, 0.48f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 100;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.position = new Vector3(0f, 0.35f, 0f);
        shape.scale = new Vector3(footprintRadius * 1.6f, footprintRadius * 0.4f, 0.05f);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.x = new ParticleSystem.MinMaxCurve(-0.12f, 0.22f);
        vel.y = new ParticleSystem.MinMaxCurve(0.45f, 0.8f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.28f, 0.22f, 0.2f), 0f),
                new GradientColorKey(new Color(0.16f, 0.16f, 0.18f), 0.5f),
                new GradientColorKey(new Color(0.12f, 0.12f, 0.14f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.65f, 0.25f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = grad;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.7f, 1f, 1.5f));
    }

    private void ApplyEmissionRates()
    {
        if (flameSystem != null)
        {
            var em = flameSystem.emission;
            em.rateOverTime = 24f * intensity;
        }
        if (emberSystem != null)
        {
            var em = emberSystem.emission;
            em.rateOverTime = 12f * intensity;
        }
        if (smokeSystem != null)
        {
            var em = smokeSystem.emission;
            em.rateOverTime = 8f * intensity;
        }
    }

    private static Texture2D CreatePixelFlameTexture(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };

        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            float ny = y / (float)(size - 1);
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Abs(x - half) / Mathf.Max(1f, half);
                // Tapered pixel-art flame silhouette (wider at bottom, pointed at top)
                float maxWidth = Mathf.Lerp(0.95f, 0.15f, ny);
                bool solid = dx <= maxWidth && !(y == 0 && dx > 0.7f);
                tex.SetPixel(x, y, solid ? Color.white : Color.clear);
            }
        }
        tex.Apply();
        return tex;
    }

    private static Texture2D CreatePixelSquareTexture(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };

        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                tex.SetPixel(x, y, Color.white);
        tex.Apply();
        return tex;
    }

    private static Texture2D CreatePixelSmokeTexture(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };

        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dist = Vector2.Distance(new Vector2(x, y), new Vector2(half, half)) / Mathf.Max(1f, half);
                tex.SetPixel(x, y, dist <= 1.05f ? Color.white : Color.clear);
            }
        }
        tex.Apply();
        return tex;
    }
}
