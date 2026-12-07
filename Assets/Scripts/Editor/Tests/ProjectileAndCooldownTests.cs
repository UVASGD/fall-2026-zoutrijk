using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class ProjectileAndCooldownTests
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
        BattleManager.i = null;
    }

    private T Track<T>(T obj) where T : Object
    {
        createdObjects.Add(obj);
        return obj;
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"Field '{fieldName}' not found on {target.GetType().Name}");
        field.SetValue(target, value);
    }

    [Test]
    public void PerformAttack_RangedImmediatelyStartsReloadCooldown_AndBlocksSecondShot()
    {
        GameObject bmObj = Track(new GameObject("TestBattleManager"));
        BattleManager bm = bmObj.AddComponent<BattleManager>();
        BattleManager.i = bm;

        UnitBase archerBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        SetPrivateField(archerBase, "vitality", 10);
        SetPrivateField(archerBase, "morale", 50);
        SetPrivateField(archerBase, "attackRange", 8);
        SetPrivateField(archerBase, "reloadTime", 3.5f);

        Weapon bow = Track(ScriptableObject.CreateInstance<Weapon>());
        SetPrivateField(bow, "isRanged", true);
        SetPrivateField(bow, "baseDamage", 5);
        SetPrivateField(archerBase, "weapon", bow);

        GameObject tileAObj = Track(new GameObject("TileA"));
        OverlayTile tileA = tileAObj.AddComponent<OverlayTile>();
        tileA.gridLocation = new Vector2Int(0, 0);

        GameObject tileBObj = Track(new GameObject("TileB"));
        OverlayTile tileB = tileBObj.AddComponent<OverlayTile>();
        tileB.gridLocation = new Vector2Int(3, 0);

        GameObject attackerObj = Track(new GameObject("Archer"));
        FieldCharacter attacker = attackerObj.AddComponent<FieldCharacter>();
        SetPrivateField(attacker, "unit", new Unit(archerBase));
        SetPrivateField(attacker, "tilePosition", tileA);
        typeof(FieldCharacter).GetProperty("UnitHP")?.SetValue(attacker, 20);
        attacker.PlayerControlled = true;

        GameObject targetObj = Track(new GameObject("Target"));
        FieldCharacter target = targetObj.AddComponent<FieldCharacter>();
        SetPrivateField(target, "unit", new Unit(archerBase));
        SetPrivateField(target, "tilePosition", tileB);
        typeof(FieldCharacter).GetProperty("UnitHP")?.SetValue(target, 20);
        target.PlayerControlled = false;

        SetPrivateField(attacker, "attackTarget", target);

        Assert.IsFalse(attacker.IsReloading);
        int initialTargetHp = target.UnitHP;

        // First ranged attack should deal fallback damage (no projectile asset) and immediately start reload cooldown
        bm.PerformAttack(attacker, target, AttackType.Ranged);

        Assert.IsTrue(attacker.IsReloading, "Ranged attacker should enter reload cooldown immediately upon firing.");
        Assert.Less(target.UnitHP, initialTargetHp, "First shot should deal damage.");

        int hpAfterFirstShot = target.UnitHP;

        // Second ranged attack while reloading must be blocked
        bm.PerformAttack(attacker, target, AttackType.Ranged);
        Assert.AreEqual(hpAfterFirstShot, target.UnitHP, "Ranged attacker must not fire again before reload cooldown expires.");
    }

    [Test]
    public void SynchronizedAIVolleyUnit_HoldsFireOnSetAttackTarget_AndFiresOnVolleyCommand()
    {
        GameObject bmObj = Track(new GameObject("TestBattleManager"));
        BattleManager bm = bmObj.AddComponent<BattleManager>();
        BattleManager.i = bm;

        UnitBase archerBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        SetPrivateField(archerBase, "vitality", 10);
        SetPrivateField(archerBase, "morale", 50);
        SetPrivateField(archerBase, "attackRange", 8);
        SetPrivateField(archerBase, "reloadTime", 3.5f);

        Weapon bow = Track(ScriptableObject.CreateInstance<Weapon>());
        SetPrivateField(bow, "isRanged", true);
        SetPrivateField(bow, "baseDamage", 5);
        SetPrivateField(archerBase, "weapon", bow);

        GameObject tileAObj = Track(new GameObject("TileA"));
        OverlayTile tileA = tileAObj.AddComponent<OverlayTile>();
        tileA.gridLocation = new Vector2Int(0, 0);

        GameObject tileBObj = Track(new GameObject("TileB"));
        OverlayTile tileB = tileBObj.AddComponent<OverlayTile>();
        tileB.gridLocation = new Vector2Int(3, 0);

        GameObject attackerObj = Track(new GameObject("EnemyArcher"));
        FieldCharacter attacker = attackerObj.AddComponent<FieldCharacter>();
        SetPrivateField(attacker, "unit", new Unit(archerBase));
        SetPrivateField(attacker, "tilePosition", tileA);
        typeof(FieldCharacter).GetProperty("UnitHP")?.SetValue(attacker, 20);
        attacker.PlayerControlled = false;
        attacker.IsSynchronizedAIVolleyUnit = true;

        GameObject targetObj = Track(new GameObject("PlayerTarget"));
        FieldCharacter target = targetObj.AddComponent<FieldCharacter>();
        SetPrivateField(target, "unit", new Unit(archerBase));
        SetPrivateField(target, "tilePosition", tileB);
        typeof(FieldCharacter).GetProperty("UnitHP")?.SetValue(target, 20);
        target.PlayerControlled = true;

        attacker.SetAttackTarget(target);
        Assert.AreEqual(FieldCharacter.BehaviorState.Idle, attacker.CurrentBehavior, "Synchronized AI archers should hold in Idle until volley command.");
        Assert.IsFalse(attacker.IsReloading);

        bool fired = attacker.TryFireSynchronizedVolleyShot(target);
        Assert.IsTrue(fired, "Synchronized volley command should fire when target is in range and not reloading.");
        Assert.IsTrue(attacker.IsReloading, "Firing a synchronized volley shot should start reload cooldown.");
        Assert.Less(target.UnitHP, 20, "Synchronized volley shot should deal damage.");

        int hpAfterFirstShot = target.UnitHP;
        Assert.IsFalse(attacker.TryFireSynchronizedVolleyShot(target), "Cannot fire another volley shot while reloading.");
        Assert.AreEqual(hpAfterFirstShot, target.UnitHP);
    }
}
