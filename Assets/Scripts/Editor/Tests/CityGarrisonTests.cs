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

    [Test]
    public void CumulativeCityVeterancy_OnlyAppliesToUnitsTrainedInThatCity()
    {
        CityBuilding trainingField = ScriptableObject.CreateInstance<CityBuilding>();
        UnitVeterancy vet1 = new UnitVeterancy();
        typeof(UnitVeterancy).GetField("veterancyPoints", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.SetValue(vet1, 1);
        trainingField.AddOnTurnEndCause(vet1);

        CityBuilding academy = ScriptableObject.CreateInstance<CityBuilding>();
        UnitVeterancy vet2 = new UnitVeterancy();
        typeof(UnitVeterancy).GetField("veterancyPoints", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.SetValue(vet2, 2);
        academy.AddOnTurnEndCause(vet2);

        city.buildings = new List<CityBuilding> { trainingField, academy };
        Assert.AreEqual(3, city.GetCumulativeTrainingVeterancy());

        // Pre-existing / foreign garrisoned unit should NOT gain city training veterancy on end turn
        CampaignUnit foreignUnit = new CampaignUnit(new UnitArmor(0, 0, 0), testUnitBase);
        city.AddToGarrison(foreignUnit);

        // Queue a unit to be trained in this city (1 turn remaining)
        var queueField = typeof(MapCity).GetField("recruitmentQueue", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var recruitment = new UnitRecruiment(new Unit(testUnitBase), 1);
        recruitment.turnsRemaining = 1;
        queueField?.SetValue(city, new List<UnitRecruiment> { recruitment });

        city.OnEndTurn();

        Assert.AreEqual(2, city.GarrisonUnitCount);
        Assert.AreEqual(0, city.Garrison[0].Veterancy, "Foreign garrisoned unit must not gain city veterancy.");
        Assert.AreEqual(3, city.Garrison[1].Veterancy, "Trained unit should receive cumulative city veterancy.");

        // Subsequent turn should not keep adding veterancy to already-trained units
        city.OnEndTurn();
        Assert.AreEqual(0, city.Garrison[0].Veterancy);
        Assert.AreEqual(3, city.Garrison[1].Veterancy);

        Object.DestroyImmediate(trainingField);
        Object.DestroyImmediate(academy);
    }

    [Test]
    public void Veterancy_PersistsThroughCitySaveData_GarrisonTransfer_AndArmySaveLoad()
    {
        CampaignUnit veteranUnit = new CampaignUnit(new UnitArmor(1, 2, 1), testUnitBase);
        veteranUnit.SetVeterancy(4);
        veteranUnit.updateUnitHealth(0.75f);
        city.AddToGarrison(veteranUnit);

        // City save data captures full unit details including veterancy
        CitySaveData citySave = city.CaptureSaveData();
        Assert.AreEqual(1, citySave.garrisonUnitDetails.Count);
        Assert.AreEqual(4, citySave.garrisonUnitDetails[0].veterancy);
        Assert.AreEqual(0.75f, citySave.garrisonUnitDetails[0].unitHealth, 0.001f);

        // Detach to army, garrison into another city, and verify veterancy survives
        Assert.AreEqual(1, city.DetachAllGarrisonToArmy(army));
        Assert.AreEqual(4, army.units[0].Veterancy);

        ArmySaveData armySave = army.CaptureSaveData();
        Assert.AreEqual(1, armySave.units.Count);
        Assert.AreEqual(4, armySave.units[0].veterancy);

        // Garrison back into city
        Assert.IsTrue(city.GarrisonArmy(army));
        Assert.AreEqual(1, city.GarrisonUnitCount);
        Assert.AreEqual(4, city.Garrison[0].Veterancy);
    }

    [Test]
    public void AssignOrDisplaceGovernor_RelocatesExistingGovernor_WhenAvailableCityHasNoGovernorOrGeneralUnit()
    {
        GameObject otherCityObj = new GameObject("OtherCity");
        MapCity otherCity = otherCityObj.AddComponent<MapCity>();
        otherCity.cityName = "Vort";
        otherCityObj.transform.position = new Vector3(5f, 0f, 0f);

        UnitBase generalUnitBase = ScriptableObject.CreateInstance<UnitBase>();
        generalUnitBase.name = "General";

        General existingGeneral = ScriptableObject.CreateInstance<General>();
        existingGeneral.name = "ExistingGen";
        General incomingGeneral = ScriptableObject.CreateInstance<General>();
        incomingGeneral.name = "IncomingGen";

        city.SetGovernor(Noble.CreateRuntimeGovernor(existingGeneral));
        city.AddToGarrison(new CampaignUnit(new UnitArmor(0, 0, 0), generalUnitBase));

        city.AssignOrDisplaceGovernor(incomingGeneral, new[] { city, otherCity });

        Assert.AreEqual(incomingGeneral, city.Governor?.AssociatedGeneral);
        Assert.AreEqual(existingGeneral, otherCity.Governor?.AssociatedGeneral);
        Assert.IsFalse(city.HasGeneralUnitInGarrison());
        Assert.IsTrue(otherCity.HasGeneralUnitInGarrison());

        Object.DestroyImmediate(otherCityObj);
        Object.DestroyImmediate(generalUnitBase);
        Object.DestroyImmediate(existingGeneral);
        Object.DestroyImmediate(incomingGeneral);
    }

    [Test]
    public void AssignOrDisplaceGovernor_BoardsIncomingGeneral_WhenOtherCityHasGeneralUnit()
    {
        GameObject otherCityObj = new GameObject("OtherCityWithGeneralUnit");
        MapCity otherCity = otherCityObj.AddComponent<MapCity>();
        otherCity.cityName = "Vort";

        UnitBase generalUnitBase = ScriptableObject.CreateInstance<UnitBase>();
        generalUnitBase.name = "General";
        otherCity.AddToGarrison(new CampaignUnit(new UnitArmor(0, 0, 0), generalUnitBase));

        General existingGeneral = ScriptableObject.CreateInstance<General>();
        existingGeneral.name = "ExistingGen";
        General incomingGeneral = ScriptableObject.CreateInstance<General>();
        incomingGeneral.name = "IncomingGen";

        city.SetGovernor(Noble.CreateRuntimeGovernor(existingGeneral));

        city.AssignOrDisplaceGovernor(incomingGeneral, new[] { city, otherCity });

        Assert.AreEqual(existingGeneral, city.Governor?.AssociatedGeneral);
        Assert.IsNull(otherCity.Governor);
        Assert.AreEqual(1, city.StationedGenerals.Count);
        Assert.AreEqual(incomingGeneral, city.StationedGenerals[0]);

        Object.DestroyImmediate(otherCityObj);
        Object.DestroyImmediate(generalUnitBase);
        Object.DestroyImmediate(existingGeneral);
        Object.DestroyImmediate(incomingGeneral);
    }

    [Test]
    public void OnEndTurn_PassivelyGrowsRecruitablePopulation_ByFivePerDevelopmentLevel()
    {
        var devField = typeof(MapCity).GetField("developmentLevel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        devField?.SetValue(city, 3);
        city.SetRecruitablePopulation(10);

        city.OnEndTurn();

        Assert.AreEqual(25, city.recruitablePopulation);

        devField?.SetValue(city, 0);
        city.OnEndTurn();

        Assert.AreEqual(30, city.recruitablePopulation);
    }
}
