using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class CampaignAITests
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
        CampaignAIController.ResetObjectives();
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

    private void SetPrivateProperty(object target, string propName, object value)
    {
        PropertyInfo prop = target.GetType().GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.IsNotNull(prop, $"Property '{propName}' not found on {target.GetType().Name}");
        prop.SetValue(target, value);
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

    private FieldArmy CreateArmy(string armyName, MapFaction owner, Region region, Vector2 pos, float unitHealth, int unitCount)
    {
        GameObject armyObj = Track(new GameObject(armyName));
        armyObj.transform.position = pos;
        FieldArmy army = armyObj.AddComponent<FieldArmy>();

        UnitBase unitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        SetPrivateField(unitBase, "unitName", "TestTroop");
        SetPrivateField(unitBase, "vitality", 10);

        List<CampaignUnit> units = new List<CampaignUnit>();
        for (int i = 0; i < unitCount; i++)
        {
            CampaignUnit cu = new CampaignUnit(new UnitArmor(0, 0, 0), unitBase);
            cu.updateUnitHealth(unitHealth);
            units.Add(cu);
        }

        army.units = units;
        army.InitializeSpawnedArmy(owner, region, armyName);
        return army;
    }

    private MapCity CreateCity(string cityName, MapFaction owner, Region region, Vector2 pos, float garrisonHealth = 0f, int garrisonCount = 0)
    {
        GameObject cityObj = Track(new GameObject(cityName));
        cityObj.transform.position = pos;
        MapCity city = cityObj.AddComponent<MapCity>();
        city.cityName = cityName;
        SetPrivateProperty(city, "owner", owner);
        SetPrivateProperty(city, "HomeRegion", region);

        if (garrisonCount > 0)
        {
            UnitBase unitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
            SetPrivateField(unitBase, "unitName", "GarrisonTroop");
            for (int i = 0; i < garrisonCount; i++)
            {
                CampaignUnit cu = new CampaignUnit(new UnitArmor(0, 0, 0), unitBase);
                cu.updateUnitHealth(garrisonHealth);
                city.AddToGarrison(cu);
            }
        }

        return city;
    }

    [Test]
    public void DecideAction_AttacksPlayerArmy_WhenViableAndCloserThanCity()
    {
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");

        FieldArmy aiArmy = CreateArmy("AI_Army", enemy, region, Vector2.zero, 100f, 3);
        FieldArmy playerArmy = CreateArmy("Player_Army", player, region, new Vector2(3f, 0f), 80f, 2);
        MapCity playerCity = CreateCity("Player_City", player, region, new Vector2(8f, 0f));

        CampaignAIDecision decision = CampaignAIController.DecideAction(
            aiArmy,
            new List<FieldArmy> { aiArmy, playerArmy },
            new List<MapCity> { playerCity },
            player,
            engagementDistance: 1f);

        Assert.AreEqual(CampaignAIActionType.AttackPlayerArmy, decision.ActionType);
        Assert.AreSame(playerArmy, decision.TargetArmy);
    }

    [Test]
    public void DecideAction_RetreatsToFriendlyCity_WhenOutnumberedByNearbyPlayerArmy()
    {
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");

        FieldArmy aiArmy = CreateArmy("AI_Weak", enemy, region, new Vector2(2f, 0f), 40f, 1);
        FieldArmy playerArmy = CreateArmy("Player_Strong", player, region, new Vector2(5f, 0f), 100f, 3);
        MapCity enemyCity = CreateCity("Enemy_SafeCity", enemy, region, new Vector2(-4f, 0f));
        MapCity playerCity = CreateCity("Player_City", player, region, new Vector2(8f, 0f));

        CampaignAIDecision decision = CampaignAIController.DecideAction(
            aiArmy,
            new List<FieldArmy> { aiArmy, playerArmy },
            new List<MapCity> { enemyCity, playerCity },
            player,
            engagementDistance: 1f);

        Assert.AreEqual(CampaignAIActionType.Retreat, decision.ActionType);
        Assert.AreSame(enemyCity, decision.TargetCity);
        Assert.AreEqual((Vector2)enemyCity.transform.position, decision.Destination);
    }

    [Test]
    public void DecideAction_RetreatsAwayFromThreat_WhenOutnumberedAndNoFriendlyCity()
    {
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");

        FieldArmy aiArmy = CreateArmy("AI_Weak", enemy, region, Vector2.zero, 40f, 1);
        FieldArmy playerArmy = CreateArmy("Player_Strong", player, region, new Vector2(4f, 0f), 100f, 3);

        CampaignAIDecision decision = CampaignAIController.DecideAction(
            aiArmy,
            new List<FieldArmy> { aiArmy, playerArmy },
            new List<MapCity>(),
            player,
            engagementDistance: 1f);

        Assert.AreEqual(CampaignAIActionType.Retreat, decision.ActionType);
        Assert.Less(decision.Destination.x, aiArmy.transform.position.x);
    }

    [Test]
    public void DecideAction_AttacksPlayerCity_WhenCityIsCloserOrOnlyTarget()
    {
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");

        FieldArmy aiArmy = CreateArmy("AI_Army", enemy, region, Vector2.zero, 100f, 3);
        FieldArmy playerArmy = CreateArmy("Player_Army", player, region, new Vector2(15f, 0f), 80f, 2);
        MapCity playerCity = CreateCity("Player_City", player, region, new Vector2(4f, 0f), 50f, 1);

        CampaignAIDecision decision = CampaignAIController.DecideAction(
            aiArmy,
            new List<FieldArmy> { aiArmy, playerArmy },
            new List<MapCity> { playerCity },
            player,
            engagementDistance: 1f);

        Assert.AreEqual(CampaignAIActionType.AttackPlayerCity, decision.ActionType);
        Assert.AreSame(playerCity, decision.TargetCity);
    }

    [Test]
    public void DecideAction_DistributesArmiesAcrossPlayerCities_WhenAnotherArmyIsCommitted()
    {
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("OMN");
        Region region = CreateRegion("R1", "Flanders");

        FieldArmy firstArmy = CreateArmy("AI_Army1", enemy, region, Vector2.zero, 100f, 3);
        FieldArmy secondArmy = CreateArmy("AI_Army2", enemy, region, new Vector2(1f, 0f), 100f, 3);
        Projectile siegeProjectile = Track(ScriptableObject.CreateInstance<Projectile>());
        SetPrivateField(siegeProjectile, "leaveCraterOnImpact", true);
        foreach (FieldArmy army in new[] { firstArmy, secondArmy })
        {
            foreach (CampaignUnit unit in army.units)
            {
                SetPrivateField(unit.UnitBase, "rangedProjectile", siegeProjectile);
            }
        }

        MapCity nearCity = CreateCity("Near_Player_City", player, region, new Vector2(5f, 0f));
        MapCity furtherCity = CreateCity("Further_Player_City", player, region, new Vector2(9f, 0f));
        List<FieldArmy> armies = new List<FieldArmy> { firstArmy, secondArmy };
        List<MapCity> cities = new List<MapCity> { nearCity, furtherCity };

        CampaignAIDecision firstDecision = CampaignAIController.DecideAction(
            firstArmy, armies, cities, player, engagementDistance: 1f);
        CampaignAIDecision secondDecision = CampaignAIController.DecideAction(
            secondArmy, armies, cities, player, engagementDistance: 1f);

        Assert.AreEqual(CampaignAIActionType.AttackPlayerCity, firstDecision.ActionType);
        Assert.AreSame(nearCity, firstDecision.TargetCity);
        Assert.AreEqual(CampaignAIActionType.AttackPlayerCity, secondDecision.ActionType);
        Assert.AreSame(furtherCity, secondDecision.TargetCity);
    }

    [Test]
    public void AIInitiatedBattle_PromptsBattlePreviewWithEnemyAsAttacker()
    {
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");

        FieldArmy aiArmy = CreateArmy("AI_Army", enemy, region, Vector2.zero, 100f, 3);
        FieldArmy playerArmy = CreateArmy("Player_Army", player, region, new Vector2(0.5f, 0f), 80f, 2);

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
        SetPrivateField(previewScreen, "GraphicsParent", graphicsParent);
        SetPrivateField(previewScreen, "headerText", Track(new GameObject("Header")).AddComponent<TextMeshProUGUI>());
        SetPrivateField(previewScreen, "attackerGeneral", Track(new GameObject("AtkImg")).AddComponent<Image>());
        SetPrivateField(previewScreen, "defenderGeneral", Track(new GameObject("DefImg")).AddComponent<Image>());
        SetPrivateField(previewScreen, "atkGenName", Track(new GameObject("AtkName")).AddComponent<TextMeshProUGUI>());
        SetPrivateField(previewScreen, "defGenName", Track(new GameObject("DefName")).AddComponent<TextMeshProUGUI>());
        SetPrivateField(previewScreen, "attackerManpower", Track(new GameObject("AtkMP")).AddComponent<TextMeshProUGUI>());
        SetPrivateField(previewScreen, "defenderManpower", Track(new GameObject("DefMP")).AddComponent<TextMeshProUGUI>());

        GameObject uiObj = Track(new GameObject("CampaignUI"));
        CampaignUI ui = uiObj.AddComponent<CampaignUI>();
        SetPrivateField(ui, "previewScreen", previewScreen);

        SetPrivateField(mgr, "battleMapMessenger", messenger);
        SetPrivateField(mgr, "terrainSampler", sampler);
        SetPrivateField(mgr, "campaignUI", ui);

        MethodInfo beginBattleMethod = typeof(CampaignMapManager).GetMethod("BeginBattle", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(beginBattleMethod);
        beginBattleMethod.Invoke(mgr, new object[] { playerArmy, aiArmy, false });

        Assert.IsTrue(graphicsParent.activeSelf, "Battle preview UI should be shown when AI attacks player army.");
        Assert.IsNotNull(messenger.battleContext);
        Assert.IsFalse(messenger.battleContext.playerAttacking, "playerAttacking should be false when AI initiates the battle.");
    }

    [Test]
    public void ManageFactionCities_QueuesBuildingsAndUnits_UsingAIFactionTreasury()
    {
        MapFaction player = CreateFaction("BRE");
        player.SetCurrency(500);
        MapFaction enemy = CreateFaction("VLA");
        enemy.SetCurrency(400);
        Region region = CreateRegion("R1", "Flanders");

        MapCity enemyCity = CreateCity("Enemy_Capital", enemy, region, Vector2.zero, 50f, 1);
        enemyCity.SetRecruitablePopulation(10);
        // Initialize queues via InitCity-like setup using reflection
        SetPrivateField(enemyCity, "constructionQueue", new List<BuildingConstruction>());
        SetPrivateField(enemyCity, "recruitmentQueue", new List<UnitRecruiment>());

        CityBuilding incomeBuilding = Track(ScriptableObject.CreateInstance<CityBuilding>());
        incomeBuilding.name = "TaxOffice";
        SetPrivateField(incomeBuilding, "constructionCost", 100);
        SetPrivateField(incomeBuilding, "constructionTime", 2);
        incomeBuilding.AddOnTurnEndCause(new PassiveIncomeEffect());
        enemyCity.availableToBuildBuildings = new List<CityBuilding> { incomeBuilding };

        UnitBase infantry = Track(ScriptableObject.CreateInstance<UnitBase>());
        infantry.name = "EnemyInfantry";
        SetPrivateField(infantry, "unitName", "Enemy Infantry");
        SetPrivateField(infantry, "vitality", 12);
        SetPrivateField(infantry, "strength", 5);
        SetPrivateField(infantry, "morale", 6);
        SetPrivateField(infantry, "recruitmentCost", 50);
        SetPrivateField(infantry, "recruitmentTime", 1);
        enemyCity.recruitableUnits = new List<UnitRecruitmentCapability>
        {
            new UnitRecruitmentCapability(infantry, 3)
        };

        CampaignAIController.ManageFactionCities(
            enemy,
            new List<MapCity> { enemyCity },
            new List<FieldArmy>(),
            player);

        Assert.AreEqual(1, enemyCity.ConstructionQueue.Count, "AI city should queue a building.");
        Assert.Greater(enemyCity.RecruitmentQueue.Count, 0, "AI city should queue unit recruitment.");
        Assert.AreEqual(500, player.CurrentCurrency, "Player treasury must not be charged by AI city actions.");
        Assert.Less(enemy.CurrentCurrency, 400, "AI treasury should be charged for AI building and recruitment.");
    }

    [Test]
    public void SelectCityDeploymentPlans_DeploysSurplusGarrison_WhileKeepingMinGarrison()
    {
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");
        MapCity enemyCity = CreateCity("Enemy_Fort", enemy, region, Vector2.zero, 80f, 5);

        CampaignAISettings settings = new CampaignAISettings
        {
            minGarrisonToKeep = 2,
            minUnitsToDeployArmy = 3,
            maxFieldArmiesPerFaction = 2
        };

        List<CampaignAIDeploymentPlan> plans = CampaignAIController.SelectCityDeploymentPlans(
            enemy,
            new List<MapCity> { enemyCity },
            new List<FieldArmy>(),
            settings);

        Assert.AreEqual(1, plans.Count);
        Assert.AreSame(enemyCity, plans[0].SourceCity);
        Assert.AreEqual(3, plans[0].UnitsToDeploy.Count, "Should deploy surplus 5 - 2 = 3 units.");
    }

    [Test]
    public void SelectCityDeploymentPlans_KeepsNeutralFactionUnitsInGarrison()
    {
        MapFaction neutral = CreateFaction("QOL");
        SetPrivateField(neutral.fBase, "isNeutral", true);
        Region region = CreateRegion("R1", "Flanders");
        MapCity city = CreateCity("Neutral_Fort", neutral, region, Vector2.zero, 80f, 5);

        List<CampaignAIDeploymentPlan> plans = CampaignAIController.SelectCityDeploymentPlans(
            neutral,
            new List<MapCity> { city },
            new List<FieldArmy>());

        Assert.AreEqual(0, plans.Count, "Neutral factions should keep their recruited units in city garrisons.");
        Assert.AreEqual(5, city.GarrisonUnitCount);
    }

    [Test]
    public void DecideAction_NeutralFactionOnlyRespondsToThreats()
    {
        MapFaction player = CreateFaction("BRE");
        MapFaction neutral = CreateFaction("MOL");
        SetPrivateField(neutral.fBase, "isNeutral", true);
        Region region = CreateRegion("R1", "Flanders");
        FieldArmy neutralArmy = CreateArmy("Neutral_Army", neutral, region, Vector2.zero, 100f, 2);
        MapCity playerCity = CreateCity("Player_City", player, region, new Vector2(8f, 0f));

        CampaignAIDecision idleDecision = CampaignAIController.DecideAction(
            neutralArmy,
            new List<FieldArmy> { neutralArmy },
            new List<MapCity> { playerCity },
            player,
            engagementDistance: 1f,
            isNeutral: true);

        Assert.AreEqual(CampaignAIActionType.None, idleDecision.ActionType, "Neutral factions should not attack player cities.");

        MapCity neutralCity = CreateCity("Neutral_City", neutral, region, new Vector2(5f, 0f));
        FieldArmy playerArmy = CreateArmy("Player_Raider", player, region, new Vector2(8f, 0f), 100f, 1);
        CampaignAIDecision defenseDecision = CampaignAIController.DecideAction(
            neutralArmy,
            new List<FieldArmy> { neutralArmy, playerArmy },
            new List<MapCity> { neutralCity, playerCity },
            player,
            engagementDistance: 1f,
            isNeutral: true);

        Assert.AreEqual(CampaignAIActionType.DefendFriendlyCity, defenseDecision.ActionType);
        Assert.AreSame(neutralCity, defenseDecision.TargetCity);
    }

    [Test]
    public void DecideAction_MergesWithFriendlyArmy_WhenCombinedForceCanBeatThreat()
    {
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");

        FieldArmy aiArmy1 = CreateArmy("AI_Army1", enemy, region, Vector2.zero, 60f, 1);
        FieldArmy aiArmy2 = CreateArmy("AI_Army2", enemy, region, new Vector2(-3f, 0f), 80f, 2);
        FieldArmy playerArmy = CreateArmy("Player_Army", player, region, new Vector2(4f, 0f), 100f, 2);

        CampaignAIDecision decision = CampaignAIController.DecideAction(
            aiArmy1,
            new List<FieldArmy> { aiArmy1, aiArmy2, playerArmy },
            new List<MapCity>(),
            player,
            engagementDistance: 1f);

        Assert.AreEqual(CampaignAIActionType.MergeWithFriendlyArmy, decision.ActionType);
        Assert.AreSame(aiArmy2, decision.TargetArmy);
    }

    [Test]
    public void DecideAction_GarrisonsInCity_WhenOutnumberedAndAdjacentToFriendlyCity()
    {
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");

        MapCity enemyCity = CreateCity("Enemy_City", enemy, region, new Vector2(0.2f, 0f));
        FieldArmy aiArmy = CreateArmy("AI_Weak", enemy, region, Vector2.zero, 40f, 1);
        FieldArmy playerArmy = CreateArmy("Player_Strong", player, region, new Vector2(4f, 0f), 100f, 3);

        CampaignAIDecision decision = CampaignAIController.DecideAction(
            aiArmy,
            new List<FieldArmy> { aiArmy, playerArmy },
            new List<MapCity> { enemyCity },
            player,
            engagementDistance: 1f);

        Assert.AreEqual(CampaignAIActionType.GarrisonInCity, decision.ActionType);
        Assert.AreSame(enemyCity, decision.TargetCity);
    }

    [Test]
    public void DecideAction_DefendsThreatenedFriendlyCity_WhenPlayerArmyApproaches()
    {
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");

        MapCity enemyCity = CreateCity("Enemy_City", enemy, region, new Vector2(5f, 0f));
        // AI army is outside threatDetectionRange of playerArmy, and strength 80 vs player 100 (0.8 >= retreat 0.7, or let's use 72 vs 100: 0.72 >= 0.70 retreat, < 0.75 minAttack)
        FieldArmy aiArmy = CreateArmy("AI_Defender", enemy, region, Vector2.zero, 72f, 1);
        FieldArmy playerArmy = CreateArmy("Player_Raider", player, region, new Vector2(8f, 0f), 100f, 1);

        CampaignAISettings settings = new CampaignAISettings
        {
            threatDetectionRange = 6f,
            cityDefenseRange = 6f,
            retreatStrengthRatio = 0.7f,
            minAttackStrengthRatio = 0.75f
        };

        CampaignAIDecision decision = CampaignAIController.DecideAction(
            aiArmy,
            new List<FieldArmy> { aiArmy, playerArmy },
            new List<MapCity> { enemyCity },
            player,
            engagementDistance: 1f,
            settings: settings);

        Assert.AreEqual(CampaignAIActionType.DefendFriendlyCity, decision.ActionType);
        Assert.AreSame(enemyCity, decision.TargetCity);
        Assert.AreSame(playerArmy, decision.TargetArmy);
    }

    [Test]
    public void ShouldGarrisonSallyForth_ReturnsTrueOnlyWhenGarrisonCanBeatBesieger()
    {
        MapFaction player = CreateFaction("BRE");
        MapFaction enemy = CreateFaction("VLA");
        Region region = CreateRegion("R1", "Flanders");

        MapCity enemyCity = CreateCity("Enemy_Fort", enemy, region, Vector2.zero, 100f, 3);
        FieldArmy strongBesieger = CreateArmy("Player_Strong", player, region, Vector2.right, 120f, 3);
        enemyCity.StartOrContinueSiege(strongBesieger);
        Assert.IsFalse(CampaignAIController.ShouldGarrisonSallyForth(enemyCity));

        FieldArmy weakBesieger = CreateArmy("Player_Weak", player, region, Vector2.right, 40f, 1);
        enemyCity.StartOrContinueSiege(weakBesieger);
        Assert.IsTrue(CampaignAIController.ShouldGarrisonSallyForth(enemyCity));
    }
}
