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
}
