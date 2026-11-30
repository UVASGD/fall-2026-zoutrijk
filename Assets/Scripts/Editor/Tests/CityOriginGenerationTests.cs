using NUnit.Framework;
using UnityEngine;

public class CityOriginGenerationTests
{
    private GameObject generatorObject;
    private ProceduralCityGenerator generator;

    [SetUp]
    public void SetUp()
    {
        generatorObject = new GameObject("TestCityGenerator");
        generator = generatorObject.AddComponent<ProceduralCityGenerator>();
        generator.mapWidth = 64;
        generator.mapLength = 64;
        generator.terrainPpu = 4;
        generator.cityMinX = 16;
        generator.cityMaxX = 48;
        generator.cityMinY = 16;
        generator.cityMaxY = 48;
    }

    [TearDown]
    public void TearDown()
    {
        if (generatorObject != null)
        {
            Object.DestroyImmediate(generatorObject);
        }
    }

    private int[,] CreateUniformSample(int size, int value)
    {
        int[,] sample = new int[size, size];
        for (int x = 0; x < size; x++)
        {
            for (int y = 0; y < size; y++)
            {
                sample[x, y] = value;
            }
        }
        return sample;
    }

    [Test]
    public void GenerateCity_WithoutCityOrigin_GeneratesNoCityCells()
    {
        int[,] sample = CreateUniformSample(16, 1);
        BattleMapSeedData seed = new BattleMapSeedData(sample, null, null);

        generator.GenerateCity(seed);

        Assert.IsFalse(generator.HasCityOrigin);
        Assert.AreEqual(new RectInt(0, 0, 0, 0), generator.ActiveCityBounds);

        ProceduralCityGenerator.CellType[,] grid = generator.CityGrid;
        for (int x = 0; x < generator.mapWidth; x++)
        {
            for (int y = 0; y < generator.mapLength; y++)
            {
                Assert.AreNotEqual(ProceduralCityGenerator.CellType.Wall, grid[x, y]);
                Assert.AreNotEqual(ProceduralCityGenerator.CellType.Gate, grid[x, y]);
                Assert.AreNotEqual(ProceduralCityGenerator.CellType.Building, grid[x, y]);
            }
        }
    }

    [Test]
    public void GenerateCity_WithOffCenterOrigin_CentersBoundsOnOrigin()
    {
        int[,] sample = CreateUniformSample(16, 1);
        sample[3, 3] = 3; // city origin in bottom-left quadrant (tile ~12,12)
        BattleMapSeedData seed = new BattleMapSeedData(sample, null, null);

        generator.GenerateCity(seed);

        Assert.IsTrue(generator.HasCityOrigin);
        Assert.Less(generator.ActiveCityBounds.x, 16);
        Assert.Less(generator.ActiveCityBounds.y, 16);
        Assert.GreaterOrEqual(generator.ActiveCityBounds.x, 0);
        Assert.GreaterOrEqual(generator.ActiveCityBounds.y, 0);
        Assert.LessOrEqual(generator.ActiveCityBounds.xMax, 64);
        Assert.LessOrEqual(generator.ActiveCityBounds.yMax, 64);
    }

    [Test]
    public void GenerateCity_WithCornerOrigin_ClampsBoundsInsideMap()
    {
        int[,] sample = CreateUniformSample(16, 1);
        sample[0, 0] = 3; // corner origin
        BattleMapSeedData seed = new BattleMapSeedData(sample, null, null);

        generator.GenerateCity(seed);

        Assert.IsTrue(generator.HasCityOrigin);
        Assert.AreEqual(0, generator.ActiveCityBounds.x);
        Assert.AreEqual(0, generator.ActiveCityBounds.y);
        Assert.LessOrEqual(generator.ActiveCityBounds.xMax, 64);
        Assert.LessOrEqual(generator.ActiveCityBounds.yMax, 64);
    }
}
