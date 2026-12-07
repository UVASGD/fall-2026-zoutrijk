using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class BattlePreviewAutoresolveTests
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
        CampaignMapManager.i = null;
    }

    private T Track<T>(T obj) where T : Object
    {
        createdObjects.Add(obj);
        return obj;
    }

    private void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"Field '{fieldName}' not found on {target.GetType().Name}");
        field.SetValue(target, value);
    }

    private MapFaction CreateFaction(string tag)
    {
        MapFactionBase fBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        fBase.name = tag;
        SetPrivateField(fBase, "factionTag", tag);
        return new MapFaction(fBase);
    }

    private Region CreateRegion(string code, string regionName)
    {
        GameObject regionObj = Track(new GameObject($"Region_{code}"));
        regionObj.AddComponent<SpriteRenderer>();
        Region region = regionObj.AddComponent<Region>();
        SetPrivateField(region, "regionCode", code);
        SetPrivateField(region, "regionName", regionName);
        region.InitializeRegion();
        return region;
    }

    private UnitBase CreateUnitBase(string assetName, int vitality = 5, int strength = 5, int agility = 5, int morale = 5)
    {
        UnitBase unitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        unitBase.name = assetName;
        SetPrivateField(unitBase, "unitName", assetName);
        SetPrivateField(unitBase, "vitality", vitality);
        SetPrivateField(unitBase, "strength", strength);
        SetPrivateField(unitBase, "agility", agility);
        SetPrivateField(unitBase, "morale", morale);
        return unitBase;
    }

    private FieldArmy CreateArmy(string name, MapFaction owner, Region region, Vector2 pos, float manpower, UnitBase unitBase)
    {
        GameObject obj = Track(new GameObject(name));
        obj.transform.position = pos;
        FieldArmy army = obj.AddComponent<FieldArmy>();
        army.units = new List<CampaignUnit>();
        CampaignUnit u = new CampaignUnit(new UnitArmor(0, 0, 0), unitBase);
        u.updateUnitHealth(manpower);
        army.units.Add(u);
        army.InitializeSpawnedArmy(owner, region, $"{name}_id", null);
        return army;
    }

    private (CampaignMapManager mgr, BattlePreviewScreen preview, GameObject graphicsParent, CampaignUI ui) CreateCampaignHarness()
    {
        GameObject mgrObj = Track(new GameObject("CampaignManager"));
        CampaignMapManager mgr = mgrObj.AddComponent<CampaignMapManager>();
        CampaignMapManager.i = mgr;

        GameObject messengerObj = Track(new GameObject("Messenger"));
        BattleMapMessenger messenger = messengerObj.AddComponent<BattleMapMessenger>();

        GameObject samplerObj = Track(new GameObject("Sampler"));
        TerrainSampler sampler = samplerObj.AddComponent<TerrainSampler>();

        GameObject previewObj = Track(new GameObject("PreviewScreen"));
        GameObject graphicsParent = Track(new GameObject("Graphics"));
        graphicsParent.SetActive(false);

        BattlePreviewScreen previewScreen = previewObj.AddComponent<BattlePreviewScreen>();
        Button fightBtn = Track(new GameObject("FightBtn")).AddComponent<Button>();
        Button autoBtn = Track(new GameObject("AutoBtn")).AddComponent<Button>();
        Button retreatBtn = Track(new GameObject("RetreatBtn")).AddComponent<Button>();

        SetPrivateField(previewScreen, "GraphicsParent", graphicsParent);
        SetPrivateField(previewScreen, "headerText", Track(new GameObject("Header")).AddComponent<TextMeshProUGUI>());
        SetPrivateField(previewScreen, "attackerGeneral", Track(new GameObject("AtkImg")).AddComponent<Image>());
        SetPrivateField(previewScreen, "defenderGeneral", Track(new GameObject("DefImg")).AddComponent<Image>());
        SetPrivateField(previewScreen, "atkGenName", Track(new GameObject("AtkName")).AddComponent<TextMeshProUGUI>());
        SetPrivateField(previewScreen, "defGenName", Track(new GameObject("DefName")).AddComponent<TextMeshProUGUI>());
        SetPrivateField(previewScreen, "attackerManpower", Track(new GameObject("AtkMP")).AddComponent<TextMeshProUGUI>());
        SetPrivateField(previewScreen, "defenderManpower", Track(new GameObject("DefMP")).AddComponent<TextMeshProUGUI>());
        SetPrivateField(previewScreen, "FightBattleButton", fightBtn);
        SetPrivateField(previewScreen, "AutoresolveButton", autoBtn);
        SetPrivateField(previewScreen, "RetreatButton", retreatBtn);

        GameObject uiObj = Track(new GameObject("CampaignUI"));
        CampaignUI ui = uiObj.AddComponent<CampaignUI>();
        SetPrivateField(ui, "previewScreen", previewScreen);
        SetPrivateField(ui, "yearText", Track(new GameObject("YearText")).AddComponent<TextMeshProUGUI>());
        SetPrivateField(ui, "moneyText", Track(new GameObject("MoneyText")).AddComponent<TextMeshProUGUI>());

        SetPrivateField(mgr, "battleMapMessenger", messenger);
        SetPrivateField(mgr, "terrainSampler", sampler);
        SetPrivateField(mgr, "campaignUI", ui);
        SetPrivateField(mgr, "fieldArmies", new List<FieldArmy>());
        SetPrivateField(mgr, "cities", new List<MapCity>());

        return (mgr, previewScreen, graphicsParent, ui);
    }

    [Test]
    public void BattleAutoresolver_StrongerPlayerWins_WithLowerCasualties()
    {
        UnitBase infantry = CreateUnitBase("Infantry", vitality: 6, strength: 6, agility: 5, morale: 6);
        CampaignUnit playerUnit = new CampaignUnit(new UnitArmor(1, 1, 1), infantry);
        playerUnit.updateUnitHealth(100f);

        CampaignUnit enemyUnit = new CampaignUnit(new UnitArmor(0, 0, 0), infantry);
        enemyUnit.updateUnitHealth(40f);

        BattleOutcomeData outcome = BattleAutoresolver.Resolve(
            new List<CampaignUnit> { playerUnit },
            new List<CampaignUnit> { enemyUnit },
            playerGeneral: null,
            enemyGeneral: null,
            isSiege: false,
            playerAttacking: true,
            locationName: "Flanders",
            randomFactorOverride: 1f);

        Assert.IsTrue(outcome.hasOutcome);
        Assert.IsTrue(outcome.playerVictory);
        Assert.Less(outcome.playerCasualties, outcome.enemyCasualties);
        Assert.IsNotNull(outcome.battleSummary);
        Assert.AreEqual("Flanders", outcome.battleSummary.locationName);
        Assert.AreEqual(100, outcome.battleSummary.playerStartingStrength);
        Assert.AreEqual(40, outcome.battleSummary.enemyStartingStrength);
        Assert.IsNotEmpty(outcome.survivingPlayerUnits);
    }

    [Test]
    public void BattleAutoresolver_SiegeDefenderBonus_FavorsGarrison()
    {
        UnitBase militia = CreateUnitBase("Militia", vitality: 5, strength: 5, agility: 5, morale: 5);
        CampaignUnit attackerUnit = new CampaignUnit(new UnitArmor(0, 0, 0), militia);
        attackerUnit.updateUnitHealth(50f);

        CampaignUnit defenderUnit = new CampaignUnit(new UnitArmor(0, 0, 0), militia);
        defenderUnit.updateUnitHealth(48f);

        BattleOutcomeData outcome = BattleAutoresolver.Resolve(
            new List<CampaignUnit> { attackerUnit },
            new List<CampaignUnit> { defenderUnit },
            playerGeneral: null,
            enemyGeneral: null,
            isSiege: true,
            playerAttacking: true,
            locationName: "Bruges",
            fallbackEnemyCommanderName: "Bruges Garrison",
            randomFactorOverride: 1f);

        Assert.IsFalse(outcome.playerVictory, "Siege defender bonus should let a 48-man garrison hold against 50 attackers.");
        Assert.AreEqual("Bruges Garrison", outcome.battleSummary.enemyGeneralName);
    }

    [Test]
    public void BattleMapMessenger_AppendUndeployedPlayerUnits_PreservesUnitsLeftInDeployment()
    {
        UnitBase infantry = CreateUnitBase("Infantry");
        UnitBase cavalry = CreateUnitBase("Cavalry");
        BattleMapMessenger messenger = Track(new GameObject("Messenger")).AddComponent<BattleMapMessenger>();
        messenger.unitDeploymentCounts.Add(new UnitDeploymentCount(infantry, 3));
        messenger.unitDeploymentCounts.Add(new UnitDeploymentCount(cavalry, 0));

        List<UnitSurvivalData> survivors = new List<UnitSurvivalData>
        {
            new UnitSurvivalData { unitBaseAssetName = infantry.name, survivingCount = 2 }
        };
        messenger.AppendUndeployedPlayerUnits(survivors);

        Dictionary<string, int> remainingByUnitType = FieldArmy.BuildSurvivalMap(survivors);
        Assert.AreEqual(5, remainingByUnitType[infantry.name]);
        Assert.IsFalse(remainingByUnitType.ContainsKey(cavalry.name));

        CampaignUnit campaignInfantry = new CampaignUnit(new UnitArmor(0, 0, 0), infantry);
        campaignInfantry.updateUnitHealth(5f);
        FieldArmy campaignArmy = Track(new GameObject("CampaignArmy")).AddComponent<FieldArmy>();
        campaignArmy.units = new List<CampaignUnit> { campaignInfantry };
        campaignArmy.ApplySurvivingUnits(remainingByUnitType);

        Assert.AreEqual(1, campaignArmy.units.Count);
        Assert.AreEqual(5f, campaignArmy.units[0].UnitHealth);
    }

    [Test]
    public void AutoresolvePendingBattle_AppliesOutcomeAndHidesPreview()
    {
        (CampaignMapManager mgr, _, GameObject graphicsParent, _) = CreateCampaignHarness();
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");
        UnitBase infantry = CreateUnitBase("Infantry");

        FieldArmy playerArmy = CreateArmy("PlayerArmy", player, region, Vector2.zero, 120f, infantry);
        FieldArmy enemyArmy = CreateArmy("EnemyArmy", enemy, region, new Vector2(0.5f, 0f), 20f, infantry);
        mgr.fieldArmies.Add(playerArmy);
        mgr.fieldArmies.Add(enemyArmy);
        SetPrivateField(mgr, "playerFaction", player);

        MethodInfo beginBattle = typeof(CampaignMapManager).GetMethod("BeginBattle", BindingFlags.Instance | BindingFlags.NonPublic);
        beginBattle.Invoke(mgr, new object[] { playerArmy, enemyArmy, true });
        Assert.IsTrue(graphicsParent.activeSelf);

        mgr.AutoresolvePendingBattle();

        Assert.IsFalse(graphicsParent.activeSelf);
        Assert.IsFalse(mgr.CanRetreatPendingBattle);
        Assert.Contains(playerArmy, mgr.fieldArmies);
        Assert.IsFalse(mgr.fieldArmies.Contains(enemyArmy), "Overwhelmed enemy army should be destroyed after autoresolve.");
    }

    [Test]
    public void RetreatPendingBattle_MovesPlayerArmyAwayAndHidesPreview()
    {
        (CampaignMapManager mgr, _, GameObject graphicsParent, _) = CreateCampaignHarness();
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");
        UnitBase infantry = CreateUnitBase("Infantry");

        FieldArmy playerArmy = CreateArmy("PlayerArmy", player, region, Vector2.zero, 50f, infantry);
        FieldArmy enemyArmy = CreateArmy("EnemyArmy", enemy, region, new Vector2(0.5f, 0f), 80f, infantry);
        mgr.fieldArmies.Add(playerArmy);
        mgr.fieldArmies.Add(enemyArmy);
        SetPrivateField(mgr, "playerFaction", player);

        MethodInfo beginBattle = typeof(CampaignMapManager).GetMethod("BeginBattle", BindingFlags.Instance | BindingFlags.NonPublic);
        beginBattle.Invoke(mgr, new object[] { playerArmy, enemyArmy, false });
        Assert.IsTrue(graphicsParent.activeSelf);
        Assert.IsTrue(mgr.CanRetreatPendingBattle);

        mgr.RetreatPendingBattle();

        Assert.IsFalse(graphicsParent.activeSelf);
        Assert.IsFalse(mgr.CanRetreatPendingBattle);
        Assert.Contains(playerArmy, mgr.fieldArmies);
        Assert.Contains(enemyArmy, mgr.fieldArmies);
    }

    [Test]
    public void BattlePreviewScreen_SetsRetreatInteractableBasedOnCanRetreat()
    {
        (_, BattlePreviewScreen preview, _, CampaignUI ui) = CreateCampaignHarness();
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");
        UnitBase infantry = CreateUnitBase("Infantry");

        FieldArmy aiArmy = CreateArmy("AIArmy", enemy, region, Vector2.zero, 60f, infantry);

        GameObject cityObj = Track(new GameObject("PlayerCity"));
        MapCity playerCity = cityObj.AddComponent<MapCity>();
        playerCity.setOwner(player);
        SetPrivateField(playerCity, "cityName", "Ghent");
        playerCity.AddToGarrison(new CampaignUnit(new UnitArmor(0, 0, 0), infantry));

        FieldInfo retreatField = typeof(BattlePreviewScreen).GetField("RetreatButton", BindingFlags.Instance | BindingFlags.NonPublic);
        Button retreatBtn = (Button)retreatField.GetValue(preview);

        ui.ShowSiegeDecision(aiArmy, playerCity, canRetreat: false);
        Assert.IsFalse(retreatBtn.interactable, "Garrison under AI siege should not be able to retreat.");

        ui.ShowSiegeDecision(aiArmy, playerCity, canRetreat: true);
        Assert.IsTrue(retreatBtn.interactable);
    }

    [Test]
    public void BeginSiegeBattle_IncludesNearbyFriendlyArmyReinforcingGarrison()
    {
        (CampaignMapManager mgr, _, _, _) = CreateCampaignHarness();
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");
        UnitBase infantry = CreateUnitBase("Infantry");

        FieldArmy playerArmy = CreateArmy("PlayerArmy", player, region, Vector2.zero, 60f, infantry);
        FieldArmy nearbyEnemyArmy = CreateArmy("NearbyEnemy", enemy, region, new Vector2(1.5f, 0f), 40f, infantry);
        mgr.fieldArmies.Add(playerArmy);
        mgr.fieldArmies.Add(nearbyEnemyArmy);

        GameObject cityObj = Track(new GameObject("EnemyCity"));
        cityObj.transform.position = new Vector2(0.5f, 0f);
        MapCity enemyCity = cityObj.AddComponent<MapCity>();
        typeof(MapCity).GetProperty("owner", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(enemyCity, enemy);
        SetPrivateField(enemyCity, "cityName", "Bruges");
        SetPrivateField(enemyCity, "homeRegion", region);
        CampaignUnit garrisonUnit = new CampaignUnit(new UnitArmor(0, 0, 0), infantry);
        garrisonUnit.updateUnitHealth(30f);
        enemyCity.AddToGarrison(garrisonUnit);
        mgr.cities.Add(enemyCity);

        MethodInfo beginSiege = typeof(CampaignMapManager).GetMethod("BeginSiegeBattle", BindingFlags.Instance | BindingFlags.NonPublic);
        beginSiege.Invoke(mgr, new object[] { playerArmy, enemyCity });

        FieldInfo messengerField = typeof(CampaignMapManager).GetField("battleMapMessenger", BindingFlags.Instance | BindingFlags.NonPublic);
        BattleMapMessenger messenger = (BattleMapMessenger)messengerField.GetValue(mgr);

        Assert.Contains(nearbyEnemyArmy.ArmyId, messenger.reinforcingEnemyArmyIds);
        Assert.AreEqual(70, messenger.battleContext.enemyArmySize);
    }

    [Test]
    public void ContinuePendingSiege_StarvesAndSurrendersCityInDevelopmentLevelTurns()
    {
        (CampaignMapManager mgr, _, _, CampaignUI ui) = CreateCampaignHarness();
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");
        UnitBase infantry = CreateUnitBase("Infantry");

        FieldArmy playerArmy = CreateArmy("PlayerArmy", player, region, Vector2.zero, 60f, infantry);
        mgr.fieldArmies.Add(playerArmy);

        GameObject cityObj = Track(new GameObject("EnemyCity"));
        cityObj.transform.position = new Vector2(0.5f, 0f);
        MapCity enemyCity = cityObj.AddComponent<MapCity>();
        enemyCity.setOwner(enemy);
        SetPrivateField(enemyCity, "cityName", "Bruges");
        SetPrivateField(enemyCity, "homeRegion", region);
        SetPrivateField(enemyCity, "developmentLevel", 3);
        enemyCity.AddToGarrison(new CampaignUnit(new UnitArmor(0, 0, 0), infantry));
        mgr.cities.Add(enemyCity);

        MethodInfo beginSiege = typeof(CampaignMapManager).GetMethod("BeginSiegeBattle", BindingFlags.Instance | BindingFlags.NonPublic);
        beginSiege.Invoke(mgr, new object[] { playerArmy, enemyCity });

        mgr.ContinuePendingSiege();
        Assert.IsTrue(enemyCity.IsUnderSiege);
        Assert.AreEqual(3, enemyCity.SiegeTurnsRemaining);
        Assert.AreEqual(enemy, enemyCity.owner);

        // Turn 1
        enemyCity.OnEndTurn();
        Assert.AreEqual(2, enemyCity.SiegeTurnsRemaining);
        Assert.AreEqual(enemy, enemyCity.owner);

        // Turn 2
        enemyCity.OnEndTurn();
        Assert.AreEqual(1, enemyCity.SiegeTurnsRemaining);
        Assert.AreEqual(enemy, enemyCity.owner);

        // Turn 3 -> city starves and surrenders to besieger
        enemyCity.OnEndTurn();
        Assert.IsFalse(enemyCity.IsUnderSiege);
        Assert.AreEqual(0, enemyCity.SiegeTurnsRemaining);
        Assert.AreEqual(player, enemyCity.owner);
        Assert.AreEqual(0, enemyCity.Garrison.Count);
    }
}
