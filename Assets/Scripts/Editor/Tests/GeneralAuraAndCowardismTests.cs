using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class GeneralAuraAndCowardismTests
{
    private readonly List<Object> createdObjects = new List<Object>();

    [SetUp]
    public void SetUp()
    {
        TraitDB.Init();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object obj in createdObjects)
        {
            if (obj != null)
            {
                Object.DestroyImmediate(obj);
            }
        }
        createdObjects.Clear();
        CampaignMapManager.i = null;
        MapManager.i = null;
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

    private General CreateGeneral(string givenName = "TestGeneral", int dread = 0, int respect = 0)
    {
        General general = Track(ScriptableObject.CreateInstance<General>());
        general.name = givenName;
        SetPrivateField(general, "givenName", givenName);

        TraitController tc = new TraitController();
        List<StatModifier> modifiers = new List<StatModifier>();
        if (dread != 0)
        {
            modifiers.Add(new StatModifier { Stat = StatType.Dread, Value = dread });
        }
        if (respect != 0)
        {
            modifiers.Add(new StatModifier { Stat = StatType.Respect, Value = respect });
        }

        if (modifiers.Count > 0)
        {
            TraitDefinition def = Track(ScriptableObject.CreateInstance<TraitDefinition>());
            def.levels = new List<TraitLevel>
            {
                new TraitLevel
                {
                    requiredPoints = 1,
                    Modifiers = modifiers
                }
            };
            tc.activeTraits["test_stats"] = new Trait(def, 1);
        }

        SetPrivateField(general, "traitController", tc);
        return general;
    }

    private FieldCharacter CreateFieldCharacter(string name, bool playerControlled, Vector3 worldPos, int morale = 5)
    {
        GameObject obj = Track(new GameObject(name));
        obj.transform.position = worldPos;
        FieldCharacter fc = obj.AddComponent<FieldCharacter>();
        fc.PlayerControlled = playerControlled;

        UnitBase unitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        unitBase.name = $"{name}_Unit";
        SetPrivateField(unitBase, "unitName", name);
        SetPrivateField(unitBase, "morale", morale);
        SetPrivateField(fc, "unit", new Unit(unitBase));

        fc.ApplyGeneralStatModifiers(0, 0, 0);
        return fc;
    }

    [Test]
    public void FriendlyGeneralAura_BuffsMoraleWithinRadius_AndRemovesWhenOutOfRange()
    {
        General friendlyGeneralData = CreateGeneral("BraveGeneral", respect: 2);
        FieldCharacter generalUnit = CreateFieldCharacter("General", playerControlled: true, worldPos: Vector3.zero);
        generalUnit.ConfigureAsGeneral(friendlyGeneralData, auraRadius: 5);

        FieldCharacter infantry = CreateFieldCharacter("Infantry", playerControlled: true, worldPos: new Vector3(3f, 0f, 0f));
        float baseMorale = infantry.MaxMorale;

        infantry.UpdateGeneralAuraMorale();
        Assert.Greater(infantry.MaxMorale, baseMorale, "Friendly general within radius should buff unit MaxMorale.");

        infantry.transform.position = new Vector3(12f, 0f, 0f);
        infantry.UpdateGeneralAuraMorale();
        Assert.AreEqual(baseMorale, infantry.MaxMorale, 0.01f, "Moving outside general radius should remove the morale buff.");
    }

    [Test]
    public void EnemyGeneralAura_DebuffsMoraleBasedOnDreadWithinRadius()
    {
        General dreadGeneralData = CreateGeneral("DreadGeneral", dread: 4);
        FieldCharacter enemyGeneral = CreateFieldCharacter("EnemyGeneral", playerControlled: false, worldPos: Vector3.zero);
        enemyGeneral.ConfigureAsGeneral(dreadGeneralData, auraRadius: 5);

        FieldCharacter playerInfantry = CreateFieldCharacter("PlayerInfantry", playerControlled: true, worldPos: new Vector3(2f, 0f, 0f));
        float baseMorale = playerInfantry.MaxMorale;

        playerInfantry.UpdateGeneralAuraMorale();
        Assert.Less(playerInfantry.MaxMorale, baseMorale, "Enemy general with Dread within radius should reduce friendly MaxMorale.");

        playerInfantry.transform.position = new Vector3(10f, 0f, 0f);
        playerInfantry.UpdateGeneralAuraMorale();
        Assert.AreEqual(baseMorale, playerInfantry.MaxMorale, 0.01f, "Moving outside enemy general radius should remove the dread debuff.");
    }

    [Test]
    public void EvaluateGeneralAbsentFromBattle_AwardsCowardism()
    {
        General general = CreateGeneral("AbsentGeneral");
        Assert.AreEqual(0, general.GetTraitPoints(TraitIDs.Cowardism));

        bool awarded = DynamicTraitEvaluator.EvaluateGeneralAbsentFromBattle(general);

        Assert.IsTrue(awarded);
        Assert.AreEqual(1, general.GetTraitPoints(TraitIDs.Cowardism));
    }

    [Test]
    public void ApplyBattleOutcome_PropagatesCowardism_WhenPlayerGeneralNotDeployed()
    {
        General playerGeneral = CreateGeneral("ShyGeneral");

        GameObject mgrObj = Track(new GameObject("CampaignManager"));
        CampaignMapManager mgr = mgrObj.AddComponent<CampaignMapManager>();
        SetPrivateField(mgr, "fieldArmies", new List<FieldArmy>());
        SetPrivateField(mgr, "cities", new List<MapCity>());

        GameObject messengerObj = Track(new GameObject("Messenger"));
        BattleMapMessenger messenger = messengerObj.AddComponent<BattleMapMessenger>();
        messenger.battleContext = new BattleContext(playerGeneral, null, 1, 1, true);
        messenger.playerGeneralDeployedOnField = false;
        messenger.battleOutcome = new BattleOutcomeData
        {
            hasOutcome = true,
            playerVictory = true
        };

        MethodInfo applyOutcome = typeof(CampaignMapManager).GetMethod("ApplyBattleOutcome", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(applyOutcome);
        applyOutcome.Invoke(mgr, new object[] { messenger });

        Assert.AreEqual(1, playerGeneral.GetTraitPoints(TraitIDs.Cowardism));
    }

    [Test]
    public void TileRadiusOverlay_CreatesAndClearsColoredLineRenderer()
    {
        GameObject mapObj = Track(new GameObject("MapManager"));
        MapManager mapMgr = mapObj.AddComponent<MapManager>();
        mapMgr.map = new Dictionary<Vector2Int, OverlayTile>();
        MapManager.i = mapMgr;

        OverlayTile CreateTile(Vector2Int loc, Vector3 pos)
        {
            GameObject tObj = Track(new GameObject($"Tile_{loc.x}_{loc.y}"));
            tObj.transform.position = pos;
            OverlayTile tile = tObj.AddComponent<OverlayTile>();
            tile.gridLocation = loc;
            mapMgr.map[loc] = tile;
            return tile;
        }

        OverlayTile origin = CreateTile(Vector2Int.zero, Vector3.zero);
        CreateTile(Vector2Int.right, new Vector3(1f, 0f, 0f));
        CreateTile(Vector2Int.up, new Vector3(0f, 1f, 0f));

        FieldCharacter generalUnit = CreateFieldCharacter("General", true, Vector3.zero);
        SetPrivateField(generalUnit, "tilePosition", origin);

        Color pink = new Color(1f, 0.41f, 0.71f, 1f);
        TileRadiusOverlay overlay = new TileRadiusOverlay("General Aura", pink);
        overlay.Update(true, generalUnit, 5);

        Assert.IsNotNull(overlay.BoundaryRenderer);
        Assert.AreEqual(pink, overlay.BoundaryRenderer.startColor);
        Assert.AreEqual(4, overlay.BoundaryRenderer.positionCount);

        GameObject rendererObj = overlay.BoundaryRenderer.gameObject;
        overlay.Clear();
        Assert.IsNull(overlay.BoundaryRenderer);
        if (rendererObj != null) Object.DestroyImmediate(rendererObj);
    }

    [Test]
    public void EnsureRuntimeInstance_ClonesGeneralSoAssetIsNotMutated()
    {
        General source = CreateGeneral("BaseAssetGeneral");
        source.AddTraitPoints(TraitIDs.SpeakingAbility, 2);

        // Simulate runtime clone by calling Instantiate + copying as EnsureRuntimeInstance does in PlayMode
        General runtimeClone = Track(Object.Instantiate(source));
        runtimeClone.name = source.name;
        SetPrivateField(runtimeClone, "<IsRuntimeInstance>k__BackingField", true);
        DynamicTraitEvaluator.EvaluateGeneralAbsentFromBattle(runtimeClone);

        Assert.AreEqual(0, source.GetTraitPoints(TraitIDs.Cowardism));
        Assert.AreEqual(1, runtimeClone.GetTraitPoints(TraitIDs.Cowardism));
    }

    [Test]
    public void ClearScorecard_ResetsAllScorecardStatsAndHistory()
    {
        General general = CreateGeneral("CampaignGeneral");
        general.Scorecard.battlesFought = 5;
        general.Scorecard.victories = 3;
        general.Scorecard.defeats = 2;
        general.Scorecard.siegesWon = 1;
        general.Scorecard.totalEnemiesDefeated = 120;
        general.Scorecard.totalFriendlyCasualties = 45;
        general.Scorecard.totalPrisonersCaptured = 12;
        general.Scorecard.battleHistory.Add(new GeneralBattleRecord { opponentName = "Rival", victory = true });
        general.Scorecard.rivalries.Add(new GeneralRivalryRecord { rivalGeneralName = "Rival", encounters = 2 });

        general.ClearScorecard();

        Assert.AreEqual(0, general.Scorecard.battlesFought);
        Assert.AreEqual(0, general.Scorecard.victories);
        Assert.AreEqual(0, general.Scorecard.defeats);
        Assert.AreEqual(0, general.Scorecard.siegesWon);
        Assert.AreEqual(0, general.Scorecard.totalEnemiesDefeated);
        Assert.AreEqual(0, general.Scorecard.totalFriendlyCasualties);
        Assert.AreEqual(0, general.Scorecard.totalPrisonersCaptured);
        Assert.AreEqual(0, general.Scorecard.battleHistory.Count);
        Assert.AreEqual(0, general.Scorecard.rivalries.Count);
    }
}
