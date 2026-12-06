using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Tilemaps;

public class LightingOverhaulTests
{
    private readonly List<Object> createdObjects = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object obj in createdObjects)
        {
            if (obj != null) Object.DestroyImmediate(obj);
        }
        createdObjects.Clear();
        BattleLightingController.i = null;
        BattleWeatherController.i = null;
    }

    private T Track<T>(T obj) where T : Object
    {
        createdObjects.Add(obj);
        return obj;
    }

    [Test]
    public void BattleLightingController_ApplyMood_UpdatesGlobalLightShadowsAndVolume()
    {
        GameObject lightObj = Track(new GameObject("GlobalLight"));
        Light2D globalLight = lightObj.AddComponent<Light2D>();
        globalLight.lightType = Light2D.LightType.Global;

        GameObject genObj = Track(new GameObject("CityGen"));
        ProceduralCityGenerator cityGen = genObj.AddComponent<ProceduralCityGenerator>();

        GameObject ctrlObj = Track(new GameObject("LightingController"));
        BattleLightingController controller = ctrlObj.AddComponent<BattleLightingController>();
        controller.ApplyMood(BattleLightingController.LightingMood.GoldenHour);

        Assert.AreEqual("Golden Hour", controller.ActivePreset.presetName);
        Assert.AreEqual(controller.ActivePreset.globalColor, globalLight.color);
        Assert.AreEqual(controller.ActivePreset.globalIntensity, globalLight.intensity, 0.001f);
        Assert.AreEqual(controller.ActivePreset.shadowColor, cityGen.shadowColor);

        Volume vol = ctrlObj.GetComponent<Volume>();
        Assert.IsNotNull(vol);
        Assert.IsNotNull(vol.sharedProfile);
        Assert.IsTrue(vol.sharedProfile.TryGet(out Bloom bloom));
        Assert.IsTrue(vol.sharedProfile.TryGet(out ColorAdjustments colorAdjustments));
        Assert.IsTrue(bloom.active);
        Assert.IsTrue(colorAdjustments.active);
    }

    [Test]
    public void PixelFireEffect_PlayAndStop_TogglesFireLight2D()
    {
        GameObject fireObj = Track(new GameObject("TestFire"));
        PixelFireEffect fire = fireObj.AddComponent<PixelFireEffect>();
        fire.EnsureInitialized();

        Light2D fireLight = fireObj.GetComponentInChildren<Light2D>(true);
        Assert.IsNotNull(fireLight);
        Assert.AreEqual(Light2D.LightType.Point, fireLight.lightType);

        fire.PlayFire();
        Assert.IsTrue(fireLight.enabled);

        fire.StopFire(true);
        Assert.IsFalse(fireLight.enabled);
    }

    [Test]
    public void StructurePlacer_AppliesLayerHeightShadingToElevatedAndRecessedLayers()
    {
        GameObject gridObj = Track(new GameObject("TestGrid"));
        gridObj.AddComponent<Grid>();

        Tilemap CreateLayer(string name)
        {
            GameObject layerObj = Track(new GameObject(name));
            layerObj.transform.SetParent(gridObj.transform);
            return layerObj.AddComponent<Tilemap>();
        }

        Tilemap recessed = CreateLayer("-1");
        Tilemap floor = CreateLayer("Floor Layer");
        Tilemap elevated = CreateLayer("+4");

        GameObject placerObj = Track(new GameObject("Placer"));
        StructurePlacer placer = placerObj.AddComponent<StructurePlacer>();
        placer.targetTilemaps = new List<Tilemap> { recessed, floor, elevated };

        Texture2D tex = Track(new Texture2D(2, 2));
        Sprite sprite = Track(Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 2f));

        StructureData data = Track(ScriptableObject.CreateInstance<StructureData>());
        data.footprint = new Vector2(1, 1);
        data.tilePalette = new List<Sprite> { sprite };
        data.layers = new List<LayerData>();
        for (int i = 0; i < 3; i++)
        {
            data.layers.Add(new LayerData
            {
                columns = new List<ColumnData>
                {
                    new ColumnData { rows = new List<int> { 0 } }
                }
            });
        }

        placer.PlaceStructure(data, Vector3Int.zero);

        Tile recessedTile = recessed.GetTile<Tile>(Vector3Int.zero);
        Tile floorTile = floor.GetTile<Tile>(Vector3Int.zero);
        Tile elevatedTile = elevated.GetTile<Tile>(Vector3Int.zero);

        Assert.IsNotNull(recessedTile);
        Assert.IsNotNull(floorTile);
        Assert.IsNotNull(elevatedTile);
        Assert.Less(recessedTile.color.r, floorTile.color.r);
        Assert.Greater(elevatedTile.color.r, floorTile.color.r);
    }

    [Test]
    public void BattleWeatherController_ApplyWeather_UpdatesLightingMetricsAndParticles()
    {
        GameObject lightObj = Track(new GameObject("GlobalLight"));
        Light2D globalLight = lightObj.AddComponent<Light2D>();
        globalLight.lightType = Light2D.LightType.Global;

        GameObject genObj = Track(new GameObject("CityGen"));
        ProceduralCityGenerator cityGen = genObj.AddComponent<ProceduralCityGenerator>();

        GameObject ctrlObj = Track(new GameObject("LightingController"));
        BattleLightingController lighting = ctrlObj.AddComponent<BattleLightingController>();
        lighting.ApplyMood(BattleLightingController.LightingMood.Daylight);
        float baseIntensity = lighting.ActivePreset.globalIntensity;
        float baseShadowAlpha = cityGen.shadowColor.a;

        GameObject weatherObj = Track(new GameObject("WeatherController"));
        BattleWeatherController weather = weatherObj.AddComponent<BattleWeatherController>();

        weather.ApplyWeather(BattleWeatherController.WeatherType.Rain, false);
        Assert.AreEqual(BattleWeatherController.WeatherType.Rain, weather.ActiveWeather);
        Assert.Less(globalLight.intensity, baseIntensity);
        Assert.Less(cityGen.shadowColor.a, baseShadowAlpha);
        ParticleSystem rainDrops = weatherObj.transform.Find("RainDrops")?.GetComponent<ParticleSystem>();
        Assert.IsNotNull(rainDrops);
        Assert.IsTrue(rainDrops.isPlaying);

        weather.ApplyWeather(BattleWeatherController.WeatherType.Sunny, false);
        Assert.AreEqual(BattleWeatherController.WeatherType.Sunny, weather.ActiveWeather);
        Assert.Greater(globalLight.intensity, baseIntensity);
        Assert.IsFalse(rainDrops.isPlaying);
        ParticleSystem sunMotes = weatherObj.transform.Find("SunMotes")?.GetComponent<ParticleSystem>();
        Assert.IsNotNull(sunMotes);
        Assert.IsTrue(sunMotes.isPlaying);

        weather.ApplyWeather(BattleWeatherController.WeatherType.Foggy, false);
        Assert.AreEqual(BattleWeatherController.WeatherType.Foggy, weather.ActiveWeather);
        Assert.Less(globalLight.intensity, baseIntensity);
        ParticleSystem fogBanks = weatherObj.transform.Find("FogBanks")?.GetComponent<ParticleSystem>();
        Assert.IsNotNull(fogBanks);
        Assert.IsTrue(fogBanks.isPlaying);
    }

    [Test]
    public void BattleWeatherController_Snow_IsWinterExclusive()
    {
        GameObject weatherObj = Track(new GameObject("WeatherController"));
        BattleWeatherController weather = weatherObj.AddComponent<BattleWeatherController>();

        weather.ApplyWeather(BattleWeatherController.WeatherType.Snow, false);
        Assert.AreEqual(BattleWeatherController.WeatherType.Rain, weather.ActiveWeather);

        weather.ApplyWeather(BattleWeatherController.WeatherType.Snow, true);
        Assert.AreEqual(BattleWeatherController.WeatherType.Snow, weather.ActiveWeather);
        ParticleSystem snowFlakes = weatherObj.transform.Find("SnowFlakes")?.GetComponent<ParticleSystem>();
        Assert.IsNotNull(snowFlakes);
        Assert.IsTrue(snowFlakes.isPlaying);
    }

    [Test]
    public void BattleMapMessenger_RandomizeBattleLighting_RespectsWinterExclusivityForWeather()
    {
        GameObject messengerObj = Track(new GameObject("Messenger"));
        BattleMapMessenger messenger = messengerObj.AddComponent<BattleMapMessenger>();

        for (int i = 0; i < 40; i++)
        {
            messenger.RandomizeBattleLighting(false);
            Assert.IsTrue(messenger.hasRandomizedWeather);
            Assert.AreNotEqual(BattleWeatherController.WeatherType.Snow, messenger.battleWeather);
            Assert.AreNotEqual(BattleLightingController.LightingMood.WinterPale, messenger.battleLightingMood);
        }

        messenger.ResetForNewBattle();
        Assert.IsFalse(messenger.hasRandomizedWeather);
        Assert.AreEqual(BattleWeatherController.WeatherType.Auto, messenger.battleWeather);
    }
}
