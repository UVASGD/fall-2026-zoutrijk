using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Controls battle scene 2D URP lighting, time-of-day/biome presets, shadow tint syncing,
/// and lightweight pixel-friendly post-processing (Bloom + ColorAdjustments).
/// </summary>
public class BattleLightingController : MonoBehaviour
{
    public enum LightingMood
    {
        Auto,
        Daylight,
        OvercastNoon,
        GoldenHour,
        DuskTorchlit,
        WinterPale
    }

    [Serializable]
    public struct LightingPreset
    {
        public string presetName;
        public Color globalColor;
        [Range(0.2f, 1.5f)] public float globalIntensity;
        public Color shadowColor;
        public Vector2 shadowDirection;
        [Range(0f, 1f)] public float bloomIntensity;
        [Range(0.5f, 2f)] public float bloomThreshold;
        [Range(-30f, 30f)] public float contrast;
        [Range(-30f, 30f)] public float saturation;
    }

    public static BattleLightingController i;

    [Header("Scene References")]
    [SerializeField] private Light2D globalLight;
    [SerializeField] private Volume postProcessVolume;
    [SerializeField] private bool enablePostProcessingVolume = true;

    [Header("Active Mood")]
    [SerializeField] private LightingMood lightingMood = LightingMood.Auto;

    private VolumeProfile runtimeProfile;
    private Bloom runtimeBloom;
    private ColorAdjustments runtimeColorAdjustments;
    private LightingPreset basePreset;
    private bool hasBasePreset;
    private bool hasWeatherModifier;
    private BattleWeatherController.WeatherType activeWeather = BattleWeatherController.WeatherType.Auto;

    public LightingPreset ActivePreset { get; private set; }
    public BattleWeatherController.WeatherType ActiveWeather => activeWeather;

    private void Awake()
    {
        if (i == null) i = this;

        BattleMapMessenger messenger = FindAnyObjectByType<BattleMapMessenger>();
        if (messenger != null)
        {
            if (messenger.hasRandomizedLighting)
            {
                lightingMood = messenger.battleLightingMood;
            }
            if (messenger.hasRandomizedWeather)
            {
                activeWeather = messenger.battleWeather;
                hasWeatherModifier = activeWeather != BattleWeatherController.WeatherType.Auto;
            }
        }

        ApplyMood(lightingMood);
    }

    private void OnDestroy()
    {
        if (i == this) i = null;
        if (runtimeProfile != null)
        {
            Destroy(runtimeProfile);
        }
    }

    /// <summary>
    /// Applies a named LightingMood preset (resolving Auto if selected) and re-applies any active weather modifier.
    /// </summary>
    public void ApplyMood(LightingMood mood)
    {
        LightingMood resolved = mood == LightingMood.Auto ? ResolveAutoMood() : mood;
        if (resolved == LightingMood.WinterPale)
        {
            BattleMapMessenger messenger = FindAnyObjectByType<BattleMapMessenger>();
            if (messenger != null && !messenger.isWinterBattle)
            {
                resolved = LightingMood.Daylight;
            }
        }
        basePreset = GetDefaultPreset(resolved);
        hasBasePreset = true;
        LightingPreset finalPreset = hasWeatherModifier
            ? GetWeatherAdjustedPreset(basePreset, activeWeather)
            : basePreset;
        ApplyPreset(finalPreset);
    }

    /// <summary>
    /// Applies a weather lighting modifier on top of the active mood preset.
    /// </summary>
    public void ApplyWeatherModifier(BattleWeatherController.WeatherType weather)
    {
        if (!hasBasePreset)
        {
            basePreset = ActivePreset.presetName != null ? ActivePreset : GetDefaultPreset(LightingMood.Daylight);
            hasBasePreset = true;
        }

        activeWeather = weather;
        hasWeatherModifier = weather != BattleWeatherController.WeatherType.Auto;

        LightingPreset finalPreset = hasWeatherModifier
            ? GetWeatherAdjustedPreset(basePreset, weather)
            : basePreset;
        ApplyPreset(finalPreset);
    }

    public static LightingPreset GetWeatherAdjustedPreset(LightingPreset source, BattleWeatherController.WeatherType weather)
    {
        LightingPreset adjusted = source;
        switch (weather)
        {
            case BattleWeatherController.WeatherType.Sunny:
                adjusted.presetName = $"{source.presetName} (Sunny)";
                adjusted.globalColor = Color.Lerp(source.globalColor, new Color(1.00f, 0.96f, 0.84f, 1f), 0.35f);
                adjusted.globalIntensity = Mathf.Clamp(source.globalIntensity * 1.12f, 0.2f, 1.5f);
                adjusted.shadowColor = new Color(
                    source.shadowColor.r,
                    source.shadowColor.g,
                    source.shadowColor.b,
                    Mathf.Clamp01(source.shadowColor.a * 1.15f));
                adjusted.bloomIntensity = Mathf.Clamp(source.bloomIntensity + 0.08f, 0f, 1f);
                adjusted.bloomThreshold = Mathf.Clamp(source.bloomThreshold - 0.05f, 0.5f, 2f);
                adjusted.contrast = Mathf.Clamp(source.contrast + 4f, -30f, 30f);
                adjusted.saturation = Mathf.Clamp(source.saturation + 6f, -30f, 30f);
                break;

            case BattleWeatherController.WeatherType.Rain:
                adjusted.presetName = $"{source.presetName} (Rain)";
                adjusted.globalColor = Color.Lerp(source.globalColor, new Color(0.68f, 0.78f, 0.94f, 1f), 0.45f);
                adjusted.globalIntensity = Mathf.Clamp(source.globalIntensity * 0.78f, 0.2f, 1.5f);
                Color rainShadow = Color.Lerp(source.shadowColor, new Color(0.05f, 0.08f, 0.18f, source.shadowColor.a), 0.4f);
                rainShadow.a = Mathf.Clamp01(source.shadowColor.a * 0.75f);
                adjusted.shadowColor = rainShadow;
                adjusted.bloomIntensity = Mathf.Clamp(source.bloomIntensity - 0.04f, 0f, 1f);
                adjusted.contrast = Mathf.Clamp(source.contrast + 2f, -30f, 30f);
                adjusted.saturation = Mathf.Clamp(source.saturation - 10f, -30f, 30f);
                break;

            case BattleWeatherController.WeatherType.Snow:
                adjusted.presetName = $"{source.presetName} (Snow)";
                adjusted.globalColor = Color.Lerp(source.globalColor, new Color(0.84f, 0.92f, 1.00f, 1f), 0.45f);
                adjusted.globalIntensity = Mathf.Clamp(source.globalIntensity * 0.94f, 0.2f, 1.5f);
                Color snowShadow = Color.Lerp(source.shadowColor, new Color(0.10f, 0.14f, 0.28f, source.shadowColor.a), 0.45f);
                snowShadow.a = Mathf.Clamp01(source.shadowColor.a * 0.80f);
                adjusted.shadowColor = snowShadow;
                adjusted.bloomIntensity = Mathf.Clamp(source.bloomIntensity + 0.05f, 0f, 1f);
                adjusted.contrast = Mathf.Clamp(source.contrast - 2f, -30f, 30f);
                adjusted.saturation = Mathf.Clamp(source.saturation - 12f, -30f, 30f);
                break;

            case BattleWeatherController.WeatherType.Foggy:
                adjusted.presetName = $"{source.presetName} (Foggy)";
                adjusted.globalColor = Color.Lerp(source.globalColor, new Color(0.78f, 0.82f, 0.86f, 1f), 0.55f);
                adjusted.globalIntensity = Mathf.Clamp(source.globalIntensity * 0.74f, 0.2f, 1.5f);
                adjusted.shadowColor = new Color(
                    source.shadowColor.r,
                    source.shadowColor.g,
                    source.shadowColor.b,
                    Mathf.Clamp01(source.shadowColor.a * 0.50f));
                adjusted.bloomIntensity = Mathf.Clamp(source.bloomIntensity + 0.06f, 0f, 1f);
                adjusted.bloomThreshold = Mathf.Clamp(source.bloomThreshold - 0.08f, 0.5f, 2f);
                adjusted.contrast = Mathf.Clamp(source.contrast - 10f, -30f, 30f);
                adjusted.saturation = Mathf.Clamp(source.saturation - 16f, -30f, 30f);
                break;
        }
        return adjusted;
    }

    /// <summary>
    /// Applies a LightingPreset to the Global Light2D, ProceduralCityGenerator shadow settings, and URP Volume.
    /// </summary>
    public void ApplyPreset(LightingPreset preset)
    {
        ActivePreset = preset;

        if (globalLight == null)
        {
            globalLight = FindGlobalLight();
        }

        if (globalLight != null)
        {
            globalLight.color = preset.globalColor;
            globalLight.intensity = preset.globalIntensity;
        }

        ProceduralCityGenerator cityGen = FindAnyObjectByType<ProceduralCityGenerator>();
        if (cityGen != null)
        {
            cityGen.shadowColor = preset.shadowColor;
            cityGen.shadowDirection = preset.shadowDirection;
        }

        if (enablePostProcessingVolume)
        {
            EnsurePostProcessingVolume();
            ApplyPostProcessing(preset);
        }
    }

    public static LightingPreset GetDefaultPreset(LightingMood mood)
    {
        switch (mood)
        {
            case LightingMood.OvercastNoon:
                return new LightingPreset
                {
                    presetName = "Overcast Noon",
                    globalColor = new Color(0.86f, 0.90f, 0.96f, 1f),
                    globalIntensity = 0.85f,
                    shadowColor = new Color(0.08f, 0.10f, 0.18f, 0.28f),
                    shadowDirection = new Vector2(0.45f, -0.35f),
                    bloomIntensity = 0.2f,
                    bloomThreshold = 1.08f,
                    contrast = 6f,
                    saturation = -4f
                };
            case LightingMood.GoldenHour:
                return new LightingPreset
                {
                    presetName = "Golden Hour",
                    globalColor = new Color(1.00f, 0.86f, 0.68f, 1f),
                    globalIntensity = 0.92f,
                    shadowColor = new Color(0.12f, 0.08f, 0.20f, 0.42f),
                    shadowDirection = new Vector2(0.85f, -0.55f),
                    bloomIntensity = 0.30f,
                    bloomThreshold = 1.00f,
                    contrast = 10f,
                    saturation = 8f
                };
            case LightingMood.DuskTorchlit:
                return new LightingPreset
                {
                    presetName = "Dusk / Torchlit",
                    globalColor = new Color(0.55f, 0.62f, 0.82f, 1f),
                    globalIntensity = 0.58f,
                    shadowColor = new Color(0.04f, 0.05f, 0.14f, 0.46f),
                    shadowDirection = new Vector2(0.75f, -0.50f),
                    bloomIntensity = 0.38f,
                    bloomThreshold = 0.95f,
                    contrast = 12f,
                    saturation = 4f
                };
            case LightingMood.WinterPale:
                return new LightingPreset
                {
                    presetName = "Winter Pale",
                    globalColor = new Color(0.84f, 0.92f, 1.00f, 1f),
                    globalIntensity = 0.88f,
                    shadowColor = new Color(0.09f, 0.12f, 0.24f, 0.34f),
                    shadowDirection = new Vector2(0.65f, -0.45f),
                    bloomIntensity = 0.22f,
                    bloomThreshold = 1.08f,
                    contrast = 8f,
                    saturation = -10f
                };
            case LightingMood.Daylight:
            default:
                return new LightingPreset
                {
                    presetName = "Crisp Daylight",
                    globalColor = new Color(0.98f, 0.96f, 0.92f, 1f),
                    globalIntensity = 0.96f,
                    shadowColor = new Color(0.06f, 0.07f, 0.16f, 0.38f),
                    shadowDirection = new Vector2(0.55f, -0.45f),
                    bloomIntensity = 0.25f,
                    bloomThreshold = 1.05f,
                    contrast = 8f,
                    saturation = 5f
                };
        }
    }

    private LightingMood ResolveAutoMood()
    {
        LightingMood[] options =
        {
            LightingMood.Daylight,
            LightingMood.Daylight,
            LightingMood.GoldenHour,
            LightingMood.OvercastNoon
        };
        return options[UnityEngine.Random.Range(0, options.Length)];
    }

    private Light2D FindGlobalLight()
    {
        Light2D[] lights = FindObjectsByType<Light2D>(FindObjectsSortMode.None);
        foreach (Light2D light2D in lights)
        {
            if (light2D != null && light2D.lightType == Light2D.LightType.Global)
            {
                return light2D;
            }
        }
        return null;
    }

    private void EnsurePostProcessingVolume()
    {
        if (postProcessVolume == null)
        {
            postProcessVolume = GetComponent<Volume>();
        }
        if (postProcessVolume == null)
        {
            postProcessVolume = gameObject.AddComponent<Volume>();
            postProcessVolume.isGlobal = true;
            postProcessVolume.priority = 1f;
        }

        if (postProcessVolume.sharedProfile == null)
        {
            runtimeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            postProcessVolume.sharedProfile = runtimeProfile;
        }

        if (!postProcessVolume.sharedProfile.TryGet(out runtimeBloom))
        {
            runtimeBloom = postProcessVolume.sharedProfile.Add<Bloom>(true);
        }

        if (!postProcessVolume.sharedProfile.TryGet(out runtimeColorAdjustments))
        {
            runtimeColorAdjustments = postProcessVolume.sharedProfile.Add<ColorAdjustments>(true);
        }
    }

    private void ApplyPostProcessing(LightingPreset preset)
    {
        if (runtimeBloom != null)
        {
            runtimeBloom.active = true;
            runtimeBloom.threshold.Override(preset.bloomThreshold);
            runtimeBloom.intensity.Override(preset.bloomIntensity);
            runtimeBloom.scatter.Override(0.45f);
        }

        if (runtimeColorAdjustments != null)
        {
            runtimeColorAdjustments.active = true;
            runtimeColorAdjustments.contrast.Override(preset.contrast);
            runtimeColorAdjustments.saturation.Override(preset.saturation);
        }
    }
}
