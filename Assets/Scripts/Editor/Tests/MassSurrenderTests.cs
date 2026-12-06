using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class MassSurrenderTests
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
        BattleManager.i = null;
        BattlefieldAnnouncer.generalSpeechBubble = null;
        BattlefieldAnnouncer.enemyGeneralSpeechBubble = null;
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

    private FieldCharacter CreateUnit(string name, bool playerControlled, Vector3 pos, UnitBase unitBase)
    {
        GameObject obj = Track(new GameObject(name));
        obj.transform.position = pos;
        FieldCharacter fc = obj.AddComponent<FieldCharacter>();
        fc.PlayerControlled = playerControlled;
        SetPrivateField(fc, "unit", new Unit(unitBase));
        return fc;
    }

    private BattleManager CreateBattleManager(int initialEnemyCount)
    {
        GameObject mgrObj = Track(new GameObject("BattleManager"));
        BattleManager mgr = mgrObj.AddComponent<BattleManager>();
        BattleManager.i = mgr;
        SetPrivateField(mgr, "battleState", BattleState.SelectUnit);
        Dictionary<string, int> groupCounts = new Dictionary<string, int>();
        SetPrivateField(mgr, "initialGroupCounts", groupCounts);
        return mgr;
    }

    [Test]
    public void TrySurrenderVastlyDecimatedSide_SurroundedGroupSurrendersWhileOtherGroupFightsOn()
    {
        UnitBase playerBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        playerBase.name = "PlayerInfantry";
        SetPrivateField(playerBase, "unitName", "Player Infantry");

        UnitBase surroundedBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        surroundedBase.name = "EnemyGroupA";
        SetPrivateField(surroundedBase, "unitName", "Enemy Group A");

        UnitBase distantBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        distantBase.name = "EnemyGroupB";
        SetPrivateField(distantBase, "unitName", "Enemy Group B");

        // 15 player units surrounding Enemy Group A (2 holdouts)
        for (int i = 0; i < 15; i++)
        {
            float angle = (i / 15f) * Mathf.PI * 2f;
            Vector3 pos = new Vector3(Mathf.Cos(angle) * 3f, Mathf.Sin(angle) * 3f, 0f);
            CreateUnit($"Player_{i}", true, pos, playerBase);
        }

        FieldCharacter holdout1 = CreateUnit("EnemyA_0", false, new Vector3(-0.5f, 0f, 0f), surroundedBase);
        FieldCharacter holdout2 = CreateUnit("EnemyA_1", false, new Vector3(0.5f, 0f, 0f), surroundedBase);
        FieldCharacter distantEnemy = CreateUnit("EnemyB_0", false, new Vector3(40f, 0f, 0f), distantBase);

        BattleManager mgr = CreateBattleManager(20);
        Dictionary<string, int> groupCounts = new Dictionary<string, int>
        {
            { $"E_{surroundedBase.GetEntityId()}", 20 },
            { $"E_{distantBase.GetEntityId()}", 20 }
        };
        SetPrivateField(mgr, "initialGroupCounts", groupCounts);

        bool surrendered = mgr.TrySurrenderVastlyDecimatedSide();

        Assert.IsTrue(surrendered);
        Assert.AreEqual(2, mgr.prisoners.Count);
        Assert.IsTrue(holdout1.IsDead);
        Assert.IsTrue(holdout2.IsDead);
        Assert.IsFalse(distantEnemy.IsDead, "Unsurrounded enemy group should keep fighting.");
        Assert.AreNotEqual(BattleState.BattleEnded, mgr.battleState, "Battle should continue while another enemy group remains.");
    }

    [Test]
    public void TrySurrenderVastlyDecimatedSide_DoesNotTrigger_WhenNotSurrounded()
    {
        UnitBase unitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        unitBase.name = "Infantry";

        // 15 player units far away (distance > 8)
        for (int i = 0; i < 15; i++)
        {
            CreateUnit($"Player_{i}", true, new Vector3(30f + i, 0f, 0f), unitBase);
        }

        FieldCharacter holdout1 = CreateUnit("Enemy_0", false, Vector3.zero, unitBase);
        BattleManager mgr = CreateBattleManager(20);

        bool surrendered = mgr.TrySurrenderVastlyDecimatedSide();

        Assert.IsFalse(surrendered);
        Assert.AreNotEqual(BattleState.BattleEnded, mgr.battleState);
        Assert.AreEqual(0, mgr.prisoners.Count);
        Assert.IsFalse(holdout1.IsDead);
    }

    [Test]
    public void GetOrCreateEnemySpeechBubble_CreatesDistinctBubble()
    {
        GameObject canvasObj = Track(new GameObject("Canvas"));
        GameObject playerBubbleObj = Track(new GameObject("PlayerBubble"));
        playerBubbleObj.transform.SetParent(canvasObj.transform);
        BattlefieldAnnouncer playerBubble = playerBubbleObj.AddComponent<BattlefieldAnnouncer>();
        BattlefieldAnnouncer.generalSpeechBubble = playerBubble;

        BattlefieldAnnouncer enemyBubble = BattlefieldAnnouncer.GetOrCreateEnemySpeechBubble();
        if (enemyBubble != null) Track(enemyBubble.gameObject);

        Assert.IsNotNull(enemyBubble);
        Assert.AreNotSame(playerBubble, enemyBubble);
        Assert.AreSame(playerBubble, BattlefieldAnnouncer.generalSpeechBubble);
        Assert.AreSame(enemyBubble, BattlefieldAnnouncer.enemyGeneralSpeechBubble);
    }

    [Test]
    public void CalculateTotalEnemyRoutChance_ZeroAtOrBelow3x_ScalesAbove3x()
    {
        Assert.AreEqual(0f, BattleManager.CalculateTotalEnemyRoutChance(30, 10));
        Assert.AreEqual(0f, BattleManager.CalculateTotalEnemyRoutChance(25, 10));

        float chanceAt4x = BattleManager.CalculateTotalEnemyRoutChance(40, 10);
        float chanceAt8x = BattleManager.CalculateTotalEnemyRoutChance(80, 10);
        Assert.Greater(chanceAt4x, 0f);
        Assert.Greater(chanceAt8x, chanceAt4x);
    }

    [Test]
    public void TryTriggerTotalEnemyRout_RoutsEnemiesWhenOutnumberedOver3x()
    {
        UnitBase unitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        unitBase.name = "Infantry";

        for (int i = 0; i < 10; i++)
        {
            CreateUnit($"Player_{i}", true, new Vector3(i, 0f, 0f), unitBase);
        }

        FieldCharacter enemy1 = CreateUnit("Enemy_0", false, new Vector3(0f, 5f, 0f), unitBase);
        FieldCharacter enemy2 = CreateUnit("Enemy_1", false, new Vector3(1f, 5f, 0f), unitBase);

        BattleManager mgr = CreateBattleManager(2);
        bool triggered = mgr.TryTriggerTotalEnemyRout(() => 0.01f);

        Assert.IsTrue(triggered);
        Assert.IsTrue(enemy1.IsRoutingToEdge);
        Assert.IsTrue(enemy2.IsRoutingToEdge);

        enemy1.DespawnFromRout();
        enemy2.DespawnFromRout();
        Assert.IsTrue(enemy1.IsDead);
        Assert.IsTrue(enemy2.IsDead);
        Assert.AreEqual(BattleState.BattleEnded, mgr.battleState);
    }
}
