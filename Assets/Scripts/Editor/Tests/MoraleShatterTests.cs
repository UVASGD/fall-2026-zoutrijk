using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class MoraleShatterTests
{
    private readonly List<Object> createdObjects = new List<Object>();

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
    }

    private T Track<T>(T obj) where T : Object
    {
        createdObjects.Add(obj);
        return obj;
    }

    private FieldCharacter CreateTestCharacter(int morale, int vitality = 10)
    {
        GameObject obj = Track(new GameObject("TestUnit"));
        FieldCharacter fc = obj.AddComponent<FieldCharacter>();

        GameObject spriteObj = Track(new GameObject("Sprite"));
        spriteObj.transform.SetParent(obj.transform, false);
        spriteObj.AddComponent<SpriteRenderer>();
        CharacterSpriteHandler spriteHandler = spriteObj.AddComponent<CharacterSpriteHandler>();
        typeof(FieldCharacter).GetField("spriteHandler", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(fc, spriteHandler);

        UnitBase uBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        typeof(UnitBase).GetField("unitName", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(uBase, "Levy");
        typeof(UnitBase).GetField("morale", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(uBase, morale);
        typeof(UnitBase).GetField("vitality", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(uBase, vitality);

        Unit unit = new Unit(uBase);
        typeof(FieldCharacter).GetField("unit", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(fc, unit);
        typeof(FieldCharacter).GetProperty("UnitHP", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(fc, unit.vitality);
        typeof(FieldCharacter).GetProperty("MaxMorale", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(fc, Mathf.Max(20f, morale * 10f));
        typeof(FieldCharacter).GetProperty("CurrentMorale", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(fc, Mathf.Max(20f, morale * 10f));

        return fc;
    }

    [Test]
    public void ApplyMoraleLoss_ShattersUnitAtZero_AndBlocksAttackOrders()
    {
        FieldCharacter routingUnit = CreateTestCharacter(morale: 3);
        FieldCharacter enemyUnit = CreateTestCharacter(morale: 5);
        enemyUnit.PlayerControlled = false;
        routingUnit.PlayerControlled = true;

        Assert.IsFalse(routingUnit.IsShattered);
        Assert.AreEqual(30f, routingUnit.MaxMorale);

        routingUnit.ApplyMoraleLoss(35f, Vector2Int.zero);

        Assert.IsTrue(routingUnit.IsShattered);
        Assert.AreEqual(0f, routingUnit.CurrentMorale);

        routingUnit.SetAttackTarget(enemyUnit);
        Assert.IsNull(routingUnit.AttackTarget);
    }

    [Test]
    public void TakeDamage_ReducesMoraleAndCanShatterUnit()
    {
        FieldCharacter lowMoraleUnit = CreateTestCharacter(morale: 2, vitality: 10);

        // 50 HP max; taking 25 damage (50% HP) deals 30 morale loss -> shatters 20 max morale
        lowMoraleUnit.TakeDamage(25, DamageType.Blunt);

        Assert.AreEqual(25, lowMoraleUnit.UnitHP);
        Assert.IsTrue(lowMoraleUnit.IsShattered);
        Assert.AreEqual(0f, lowMoraleUnit.CurrentMorale);
    }

    [Test]
    public void ShatteredUnit_RecoversMoraleOverTime_AndReturnsToBattle()
    {
        FieldCharacter unit = CreateTestCharacter(morale: 4);
        unit.ApplyMoraleLoss(50f, Vector2Int.zero);
        Assert.IsTrue(unit.IsShattered);
        Assert.AreEqual(0f, unit.CurrentMorale);

        // Simulate time passing until morale reaches recovery threshold (55% of 40 = 22)
        unit.UpdateShatteredMoraleRecovery(3.0f); // +24 morale
        Assert.IsFalse(unit.IsShattered);
        Assert.GreaterOrEqual(unit.CurrentMorale, unit.MaxMorale * 0.55f);
        Assert.AreEqual(FieldCharacter.BehaviorState.Idle, unit.CurrentBehavior);
    }

    [Test]
    public void Fatigue_DrainsWhenMovingAndReplenishesSlightlyWhenIdle()
    {
        FieldCharacter unit = CreateTestCharacter(morale: 5);
        Assert.AreEqual(1f, unit.FatigueRatio, 0.001f);

        typeof(FieldCharacter).GetProperty("CurrentBehavior", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.SetValue(unit, FieldCharacter.BehaviorState.Moving);
        unit.UpdateFatigue(4.0f);
        float afterMove = unit.CurrentFatigue;
        Assert.Less(afterMove, 100f);

        typeof(FieldCharacter).GetProperty("CurrentBehavior", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.SetValue(unit, FieldCharacter.BehaviorState.Idle);
        unit.UpdateFatigue(2.0f);
        Assert.Greater(unit.CurrentFatigue, afterMove);
        Assert.LessOrEqual(unit.CurrentFatigue, 100f);
    }

    [Test]
    public void LowFatigue_PenalizesMoraleAndMovementSpeed()
    {
        FieldCharacter unit = CreateTestCharacter(morale: 5);
        typeof(FieldCharacter).GetField("baseBattleMaxMorale", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.SetValue(unit, 50f);

        float restedSpeed = unit.CurrentMoveSpeed;
        float restedMaxMorale = unit.MaxMorale;

        // Above 50% fatigue: no penalty
        unit.ConsumeFatigue(40f); // 60% fatigue
        unit.UpdateGeneralAuraMorale();
        Assert.AreEqual(restedSpeed, unit.CurrentMoveSpeed, 0.001f);
        Assert.AreEqual(restedMaxMorale, unit.MaxMorale, 0.001f);

        // Exhausted (0% fatigue): movement speed and morale are penalized
        unit.ConsumeFatigue(60f); // 0% fatigue
        unit.UpdateGeneralAuraMorale();
        Assert.Less(unit.CurrentMoveSpeed, restedSpeed);
        Assert.Less(unit.MaxMorale, restedMaxMorale);
        Assert.Less(unit.CurrentMorale, restedMaxMorale);
    }

    [Test]
    public void UnhitUnit_ResistsShatteringFromNearbyAllyDeaths()
    {
        FieldCharacter unhitWitness = CreateTestCharacter(morale: 2, vitality: 10);
        unhitWitness.PlayerControlled = true;

        GameObject gridObj = Track(new GameObject("Grid"));
        Grid grid = gridObj.AddComponent<Grid>();
        OverlayTile witnessTile = Track(new GameObject("WitnessTile")).AddComponent<OverlayTile>();
        witnessTile.gridLocation = Vector2Int.zero;
        witnessTile.transform.SetParent(grid.transform);

        typeof(FieldCharacter).GetField("tilePosition", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.SetValue(unhitWitness, witnessTile);

        MethodInfo deathMethod = typeof(FieldCharacter).GetMethod("FieldUnitDeath", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(deathMethod);

        for (int i = 0; i < 6; i++)
        {
            FieldCharacter dyingAlly = CreateTestCharacter(morale: 2, vitality: 10);
            dyingAlly.PlayerControlled = true;
            OverlayTile allyTile = Track(new GameObject($"AllyTile_{i}")).AddComponent<OverlayTile>();
            allyTile.gridLocation = new Vector2Int(1, 0);
            allyTile.transform.SetParent(grid.transform);
            typeof(FieldCharacter).GetField("tilePosition", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(dyingAlly, allyTile);

            deathMethod.Invoke(dyingAlly, null);
        }

        Assert.IsFalse(unhitWitness.IsShattered);
        Assert.GreaterOrEqual(unhitWitness.CurrentMorale, unhitWitness.MaxMorale * 0.25f);
    }
}
