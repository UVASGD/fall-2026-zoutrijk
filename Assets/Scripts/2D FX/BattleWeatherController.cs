using UnityEngine;

/// <summary>
/// Controls battle scene weather particle systems (Sunny, Rain, winter-exclusive Snow, Foggy)
/// and synchronizes weather lighting modifiers with BattleLightingController.
/// </summary>
public class BattleWeatherController : MonoBehaviour
{
    public enum WeatherType
    {
        Auto,
        Sunny,
        Rain,
        Snow,
        Foggy
    }

    public static BattleWeatherController i;

    [Header("Active Weather")]
    [SerializeField] private WeatherType weatherType = WeatherType.Auto;
    [SerializeField] private bool followMainCamera = true;
    [SerializeField] private float cameraPadding = 4f;

    [Header("Rendering")]
    [SerializeField] private string sortingLayerName = "Cloud";
    [SerializeField] private int sortingOrder = 20;

    private ParticleSystem rainDropsSystem;
    private ParticleSystem rainSplashesSystem;
    private ParticleSystem snowFlakesSystem;
    private ParticleSystem snowFlurriesSystem;
    private ParticleSystem fogBanksSystem;
    private ParticleSystem fogVeilSystem;
    private ParticleSystem sunMotesSystem;
    private ParticleSystem sunRaysSystem;

    private Material sharedParticleMaterial;
    private Texture2D rainTexture;
    private Texture2D splashTexture;
    private Texture2D snowFlakeTexture;
    private Texture2D snowSpeckTexture;
    private Texture2D fogTexture;
    private Texture2D sunMoteTexture;
    private Texture2D sunRayTexture;

    private Bounds fallbackBounds = new Bounds(Vector3.zero, new Vector3(36f, 24f, 1f));
    private bool hasMapBounds;
    private bool initialized;

    public WeatherType ActiveWeather { get; private set; } = WeatherType.Sunny;

    private void Awake()
    {
        if (i == null) i = this;

        BattleMapMessenger messenger = FindAnyObjectByType<BattleMapMessenger>();
        bool isWinter = messenger != null && messenger.isWinterBattle;
        if (messenger != null && messenger.hasRandomizedWeather)
        {
            weatherType = messenger.battleWeather;
        }

        ApplyWeather(weatherType, isWinter);
    }

    private void Update()
    {
        if (!initialized || !followMainCamera || hasMapBounds) return;

        Camera cam = ResolveBattleCamera();
        if (cam == null) return;

        Vector3 camPos = cam.transform.position;
        transform.position = new Vector3(camPos.x, camPos.y, 0f);

        float height = cam.orthographic
            ? cam.orthographicSize * 2f + cameraPadding * 2f
            : 24f;
        float width = cam.orthographic
            ? height * Mathf.Max(1f, cam.aspect) + cameraPadding * 2f
            : 36f;

        ResizeActiveEmitterBoxes(width, height);
    }

    private void OnDestroy()
    {
        if (i == this) i = null;

        SafeDestroy(sharedParticleMaterial);
        SafeDestroy(rainTexture);
        SafeDestroy(splashTexture);
        SafeDestroy(snowFlakeTexture);
        SafeDestroy(snowSpeckTexture);
        SafeDestroy(fogTexture);
        SafeDestroy(sunMoteTexture);
        SafeDestroy(sunRayTexture);
    }

    /// <summary>
    /// Sizes and centers the weather emitters to cover the entire battlemap bounds.
    /// </summary>
    public void ConfigureForMapBounds(Bounds worldBounds)
    {
        fallbackBounds = worldBounds;
        hasMapBounds = true;

        float width = Mathf.Max(32f, worldBounds.size.x + 12f);
        float height = Mathf.Max(24f, worldBounds.size.y + 12f);
        transform.position = new Vector3(worldBounds.center.x, worldBounds.center.y, 0f);
        ResizeActiveEmitterBoxes(width, height);
        PrewarmActiveSystems();
    }

    /// <summary>
    /// Applies a weather preset using BattleMapMessenger's winter flag if available.
    /// </summary>
    public void ApplyWeather(WeatherType weather)
    {
        BattleMapMessenger messenger = FindAnyObjectByType<BattleMapMessenger>();
        bool isWinter = messenger != null && messenger.isWinterBattle;
        ApplyWeather(weather, isWinter);
    }

    /// <summary>
    /// Applies a weather preset, enforcing that Snow is winter-exclusive.
    /// </summary>
    public void ApplyWeather(WeatherType weather, bool isWinterBattle)
    {
        EnsureInitialized();

        WeatherType resolved = weather == WeatherType.Auto
            ? ResolveAutoWeather(isWinterBattle)
            : weather;

        if (resolved == WeatherType.Snow && !isWinterBattle)
        {
            resolved = WeatherType.Rain;
        }

        weatherType = resolved;
        ActiveWeather = resolved;

        StopAllSystems();

        switch (resolved)
        {
            case WeatherType.Rain:
                PlayWithPrewarm(rainDropsSystem);
                PlayWithPrewarm(rainSplashesSystem);
                ProceduralCityGenerator cityGen = FindAnyObjectByType<ProceduralCityGenerator>();
                cityGen?.ApplyRainMudIfNeeded();
                break;
            case WeatherType.Snow:
                PlayWithPrewarm(snowFlakesSystem);
                PlayWithPrewarm(snowFlurriesSystem);
                break;
            case WeatherType.Foggy:
                PlayWithPrewarm(fogVeilSystem, 6f);
                PlayWithPrewarm(fogBanksSystem, 6f);
                break;
            case WeatherType.Sunny:
            default:
                PlayWithPrewarm(sunMotesSystem);
                PlayWithPrewarm(sunRaysSystem);
                break;
        }

        if (hasMapBounds)
        {
            ConfigureForMapBounds(fallbackBounds);
        }

        BattleLightingController lighting = BattleLightingController.i != null
            ? BattleLightingController.i
            : FindAnyObjectByType<BattleLightingController>();
        if (lighting != null)
        {
            lighting.ApplyWeatherModifier(resolved);
        }
    }

    public void EnsureInitialized()
    {
        if (initialized) return;
        initialized = true;

        Shader spriteShader = Shader.Find("Sprites/Default");
        if (spriteShader == null) spriteShader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        sharedParticleMaterial = new Material(spriteShader);

        rainTexture = CreateRainTexture();
        splashTexture = CreateSplashTexture();
        snowFlakeTexture = CreateSnowflakeTexture();
        snowSpeckTexture = CreateSquareTexture(2, FilterMode.Point);
        fogTexture = CreateFogTexture(48, 32);
        sunMoteTexture = CreateSnowflakeTexture();
        sunRayTexture = CreateSunRayTexture();

        rainDropsSystem = CreateLayer("RainDrops", rainTexture, sortingOrder + 1, ConfigureRainDrops);
        rainSplashesSystem = CreateLayer("RainSplashes", splashTexture, sortingOrder, ConfigureRainSplashes);
        snowFlakesSystem = CreateLayer("SnowFlakes", snowFlakeTexture, sortingOrder + 1, ConfigureSnowFlakes);
        snowFlurriesSystem = CreateLayer("SnowFlurries", snowSpeckTexture, sortingOrder, ConfigureSnowFlurries);
        fogVeilSystem = CreateLayer("FogVeil", fogTexture, sortingOrder, ConfigureFogVeil);
        fogBanksSystem = CreateLayer("FogBanks", fogTexture, sortingOrder + 1, ConfigureFogBanks);
        sunMotesSystem = CreateLayer("SunMotes", sunMoteTexture, sortingOrder + 1, ConfigureSunMotes);
        sunRaysSystem = CreateLayer("SunRays", sunRayTexture, sortingOrder, ConfigureSunRays);
    }

    public static WeatherType ResolveAutoWeather(bool isWinterBattle)
    {
        WeatherType[] pool = isWinterBattle
            ? new[] { WeatherType.Snow, WeatherType.Snow, WeatherType.Foggy, WeatherType.Sunny }
            : new[] { WeatherType.Sunny, WeatherType.Sunny, WeatherType.Rain, WeatherType.Foggy };

        return pool[Random.Range(0, pool.Length)];
    }

    private void StopAllSystems()
    {
        StopSystem(rainDropsSystem);
        StopSystem(rainSplashesSystem);
        StopSystem(snowFlakesSystem);
        StopSystem(snowFlurriesSystem);
        StopSystem(fogVeilSystem);
        StopSystem(fogBanksSystem);
        StopSystem(sunMotesSystem);
        StopSystem(sunRaysSystem);
    }

    private static void StopSystem(ParticleSystem ps)
    {
        if (ps != null)
        {
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }

    private void ResizeActiveEmitterBoxes(float width, float height)
    {
        float areaScale = Mathf.Clamp((width * height) / (36f * 24f), 1f, 8f);

        SetBoxAndDensity(rainDropsSystem, new Vector3(width, height, 0.1f), Vector3.zero, 240f * areaScale, 600);
        SetBoxAndDensity(rainSplashesSystem, new Vector3(width, height, 0.1f), Vector3.zero, 90f * areaScale, 200);
        SetBoxAndDensity(snowFlakesSystem, new Vector3(width, height, 0.1f), Vector3.zero, 65f * areaScale, 500);
        SetBoxAndDensity(snowFlurriesSystem, new Vector3(width, height, 0.1f), Vector3.zero, 85f * areaScale, 400);
        SetBoxAndDensity(fogVeilSystem, new Vector3(width, height, 0.1f), Vector3.zero, 14f * areaScale, 140);
        SetBoxAndDensity(fogBanksSystem, new Vector3(width, height, 0.1f), Vector3.zero, 28f * areaScale, 240);
        SetBoxAndDensity(sunMotesSystem, new Vector3(width, height, 0.1f), Vector3.zero, 24f * areaScale, 160);
        SetBoxAndDensity(sunRaysSystem, new Vector3(width, height, 0.1f), Vector3.zero, 3f * areaScale, 24);
    }

    private static void SetBoxAndDensity(ParticleSystem ps, Vector3 scale, Vector3 localOffset, float rateOverTime, int baseMaxParticles)
    {
        if (ps == null) return;
        ps.transform.localPosition = localOffset;
        var shape = ps.shape;
        shape.scale = scale;

        var emission = ps.emission;
        emission.rateOverTime = rateOverTime;

        var main = ps.main;
        main.maxParticles = Mathf.CeilToInt(baseMaxParticles * Mathf.Max(1f, rateOverTime / Mathf.Max(1f, baseMaxParticles * 0.25f)));
    }

    private void PrewarmActiveSystems()
    {
        PrewarmIfPlaying(rainDropsSystem);
        PrewarmIfPlaying(rainSplashesSystem);
        PrewarmIfPlaying(snowFlakesSystem);
        PrewarmIfPlaying(snowFlurriesSystem);
        PrewarmIfPlaying(fogVeilSystem, 6f);
        PrewarmIfPlaying(fogBanksSystem, 6f);
        PrewarmIfPlaying(sunMotesSystem);
        PrewarmIfPlaying(sunRaysSystem);
    }

    private static void PlayWithPrewarm(ParticleSystem ps, float prewarmSeconds = 2.5f)
    {
        if (ps == null) return;
        ps.Simulate(prewarmSeconds, true, true);
        ps.Play();
    }

    private static void PrewarmIfPlaying(ParticleSystem ps, float prewarmSeconds = 2.5f)
    {
        if (ps == null || !ps.isPlaying) return;
        ps.Simulate(prewarmSeconds, true, true);
        ps.Play();
    }

    private static Camera ResolveBattleCamera()
    {
        if (Camera.main != null) return Camera.main;
        ClickDragCam clickCam = FindAnyObjectByType<ClickDragCam>();
        return clickCam != null ? clickCam.GetComponent<Camera>() : null;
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

    private void ConfigureRainDrops(ParticleSystem ps)
    {
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 1.6f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.28f, 0.42f);
        main.startRotation = 0.22f;
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.66f, 0.80f, 0.96f, 0.50f),
            new Color(0.80f, 0.90f, 1.00f, 0.68f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 600;

        var emission = ps.emission;
        emission.rateOverTime = 240f;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(36f, 8f, 0.1f);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-3.6f, -4.4f);
        vel.y = new ParticleSystem.MinMaxCurve(-14.5f, -18.0f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
    }

    private void ConfigureRainSplashes(ParticleSystem ps)
    {
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.26f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.24f);
        main.startColor = new Color(0.75f, 0.86f, 0.98f, 0.42f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 200;

        var emission = ps.emission;
        emission.rateOverTime = 90f;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(32f, 20f, 0.1f);

        var col = ps.colorOverLifetime;
        col.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0.6f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;
    }

    private void ConfigureSnowFlakes(ParticleSystem ps)
    {
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(5.5f, 8.5f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.24f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.90f, 0.95f, 1.00f, 0.72f),
            new Color(1.00f, 1.00f, 1.00f, 0.92f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 500;

        var emission = ps.emission;
        emission.rateOverTime = 65f;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(36f, 10f, 0.1f);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-0.8f, 0.3f);
        vel.y = new ParticleSystem.MinMaxCurve(-1.4f, -2.5f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = new ParticleSystem.MinMaxCurve(0.65f);
        noise.frequency = 0.45f;
        noise.scrollSpeed = 0.25f;
        noise.positionAmount = 1f;

        var col = ps.colorOverLifetime;
        col.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(1f, 0.8f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;
    }

    private void ConfigureSnowFlurries(ParticleSystem ps)
    {
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(4.5f, 7.0f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.11f);
        main.startColor = new Color(0.88f, 0.94f, 1.00f, 0.55f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 400;

        var emission = ps.emission;
        emission.rateOverTime = 85f;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(36f, 12f, 0.1f);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-1.2f, -0.2f);
        vel.y = new ParticleSystem.MinMaxCurve(-1.8f, -3.0f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = new ParticleSystem.MinMaxCurve(0.45f);
        noise.frequency = 0.6f;
    }

    private void ConfigureFogVeil(ParticleSystem ps)
    {
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(9.0f, 13.0f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(22.0f, 34.0f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-0.25f, 0.25f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.76f, 0.82f, 0.88f, 0.08f),
            new Color(0.84f, 0.88f, 0.92f, 0.13f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 140;

        var emission = ps.emission;
        emission.rateOverTime = 14f;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(40f, 24f, 0.1f);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
        vel.y = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        var col = ps.colorOverLifetime;
        col.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;
    }

    private void ConfigureFogBanks(ParticleSystem ps)
    {
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(7.5f, 11.5f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(13.0f, 22.0f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-0.35f, 0.35f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.78f, 0.84f, 0.90f, 0.09f),
            new Color(0.86f, 0.90f, 0.94f, 0.16f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 240;

        var emission = ps.emission;
        emission.rateOverTime = 28f;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(40f, 24f, 0.1f);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
        vel.y = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = new ParticleSystem.MinMaxCurve(0.4f);
        noise.frequency = 0.25f;
        noise.scrollSpeed = 0.15f;

        var col = ps.colorOverLifetime;
        col.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.22f), new GradientAlphaKey(1f, 0.72f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;
    }

    private void ConfigureSunMotes(ParticleSystem ps)
    {
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(4.0f, 7.0f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1.00f, 0.92f, 0.62f, 0.42f),
            new Color(1.00f, 0.97f, 0.78f, 0.65f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 160;

        var emission = ps.emission;
        emission.rateOverTime = 24f;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(32f, 20f, 0.1f);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-0.25f, 0.35f);
        vel.y = new ParticleSystem.MinMaxCurve(0.15f, 0.45f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = new ParticleSystem.MinMaxCurve(0.3f);
        noise.frequency = 0.5f;

        var col = ps.colorOverLifetime;
        col.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;
    }

    private void ConfigureSunRays(ParticleSystem ps)
    {
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(5.0f, 8.0f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(3.5f, 5.5f);
        main.startRotation = -0.35f;
        main.startColor = new Color(1.00f, 0.94f, 0.72f, 0.08f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 24;

        var emission = ps.emission;
        emission.rateOverTime = 3f;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(36f, 12f, 0.1f);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0.15f, 0.35f);
        vel.y = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        var col = ps.colorOverLifetime;
        col.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.3f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;
    }

    private static Texture2D CreateRainTexture()
    {
        Texture2D tex = new Texture2D(2, 10, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        for (int y = 0; y < 10; y++)
        {
            float alpha = Mathf.Sin((y + 0.5f) / 10f * Mathf.PI);
            Color c = new Color(1f, 1f, 1f, alpha);
            tex.SetPixel(0, y, c);
            tex.SetPixel(1, y, new Color(1f, 1f, 1f, alpha * 0.7f));
        }
        tex.Apply();
        return tex;
    }

    private static Texture2D CreateSplashTexture()
    {
        Texture2D tex = new Texture2D(4, 2, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                bool pixelOn = (y == 0 && (x == 1 || x == 2)) || (y == 1 && (x == 0 || x == 3));
                tex.SetPixel(x, y, pixelOn ? Color.white : Color.clear);
            }
        }
        tex.Apply();
        return tex;
    }

    private static Texture2D CreateSnowflakeTexture()
    {
        Texture2D tex = new Texture2D(4, 4, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                float dx = Mathf.Abs(x - 1.5f);
                float dy = Mathf.Abs(y - 1.5f);
                float dist = dx + dy;
                float a = dist <= 1.6f ? 1f : (dist <= 2.2f ? 0.45f : 0f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }
        tex.Apply();
        return tex;
    }

    private static Texture2D CreateSquareTexture(int size, FilterMode mode)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = mode,
            wrapMode = TextureWrapMode.Clamp
        };
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                tex.SetPixel(x, y, Color.white);
            }
        }
        tex.Apply();
        return tex;
    }

    private static Texture2D CreateFogTexture(int width, int height)
    {
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        for (int y = 0; y < height; y++)
        {
            float ny = (y + 0.5f) / height * 2f - 1f;
            for (int x = 0; x < width; x++)
            {
                float nx = (x + 0.5f) / width * 2f - 1f;
                float dist = Mathf.Sqrt(nx * nx + ny * ny);
                float radial = Mathf.SmoothStep(1f, 0.15f, dist);
                float n1 = Mathf.PerlinNoise(x * 0.14f + 4.2f, y * 0.18f + 9.7f);
                float n2 = Mathf.PerlinNoise(x * 0.30f + 21.3f, y * 0.34f + 15.1f);
                float wisp = Mathf.Lerp(0.55f, 1.15f, n1 * 0.65f + n2 * 0.35f);
                float alpha = Mathf.Clamp01(radial * wisp);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }
        tex.Apply();
        return tex;
    }

    private static Texture2D CreateSunRayTexture()
    {
        Texture2D tex = new Texture2D(6, 24, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        for (int y = 0; y < 24; y++)
        {
            float vy = Mathf.Sin((y + 0.5f) / 24f * Mathf.PI);
            for (int x = 0; x < 6; x++)
            {
                float vx = Mathf.Sin((x + 0.5f) / 6f * Mathf.PI);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, vx * vy));
            }
        }
        tex.Apply();
        return tex;
    }

    private static void SafeDestroy(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }
}
