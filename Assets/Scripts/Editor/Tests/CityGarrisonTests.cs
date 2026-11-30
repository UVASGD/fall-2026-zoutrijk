using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

public class CityGarrisonTests
{
    private GameObject cityObject;
    private GameObject armyObject;
    private MapCity city;
    private FieldArmy army;
    private UnitBase testUnitBase;

    [SetUp]
    public void SetUp()
    {
        cityObject = new GameObject("TestCity");
        city = cityObject.AddComponent<MapCity>();
        city.cityName = "Pobin";

        armyObject = new GameObject("TestArmy");
        army = armyObject.AddComponent<FieldArmy>();
        army.units = new List<CampaignUnit>();

        testUnitBase = ScriptableObject.CreateInstance<UnitBase>();
        testUnitBase.name = "TestInfantry";
    }

    [TearDown]
    public void TearDown()
    {
        if (cityObject != null) Object.DestroyImmediate(cityObject);
        if (armyObject != null) Object.DestroyImmediate(armyObject);
        if (testUnitBase != null) Object.DestroyImmediate(testUnitBase);
    }

    [Test]
    public void City_StartsGarrisonLess_WhenNoUnitsAdded()
    {
        Assert.IsFalse(city.HasGarrison);
        Assert.AreEqual(0, city.GarrisonUnitCount);
    }

    [Test]
    public void GarrisonArmy_TransfersUnitsToCity_AndClearsSourceArmy()
    {
        army.units.Add(new CampaignUnit(new UnitArmor(1, 1, 1), testUnitBase));
        army.units.Add(new CampaignUnit(new UnitArmor(2, 0, 1), testUnitBase));

        bool result = city.GarrisonArmy(army);

        Assert.IsTrue(result);
        Assert.IsTrue(city.HasGarrison);
        Assert.AreEqual(2, city.GarrisonUnitCount);
        Assert.AreEqual(0, army.units.Count);
    }

    [Test]
    public void DetachAllGarrisonToArmy_LeavesCityGarrisonLess()
    {
        city.AddToGarrison(new CampaignUnit(new UnitArmor(1, 0, 0), testUnitBase));
        Assert.IsTrue(city.HasGarrison);

        int moved = city.DetachAllGarrisonToArmy(army);

        Assert.AreEqual(1, moved);
        Assert.IsFalse(city.HasGarrison);
        Assert.AreEqual(0, city.GarrisonUnitCount);
        Assert.AreEqual(1, army.units.Count);
    }

    [Test]
    public void OnCityOccupation_ClearsEnemyGarrison_AndLeavesCityGarrisonLess()
    {
        city.AddToGarrison(new CampaignUnit(new UnitArmor(1, 1, 1), testUnitBase));
        Assert.IsTrue(city.HasGarrison);

        MapFactionBase factionBase = ScriptableObject.CreateInstance<MapFactionBase>();
        MapFaction occupier = new MapFaction(factionBase);

        city.OnCityOccupation(occupier);

        Assert.AreEqual(occupier, city.owner);
        Assert.IsFalse(city.HasGarrison);
        Assert.AreEqual(0, city.GarrisonUnitCount);

        Object.DestroyImmediate(factionBase);
    }
}
