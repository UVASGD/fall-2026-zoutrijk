using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;

public class FormationAndBannerTests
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
        MouseController.i = null;
    }

    private T Track<T>(T obj) where T : Object
    {
        createdObjects.Add(obj);
        return obj;
    }

    private FieldCharacter CreateUnit(string name, bool playerControlled, Vector2Int gridPos)
    {
        GameObject obj = Track(new GameObject(name));
        FieldCharacter fc = obj.AddComponent<FieldCharacter>();
        fc.PlayerControlled = playerControlled;

        GameObject spriteObj = Track(new GameObject("Sprite"));
        spriteObj.transform.SetParent(obj.transform, false);
        spriteObj.AddComponent<SpriteRenderer>();
        CharacterSpriteHandler spriteHandler = spriteObj.AddComponent<CharacterSpriteHandler>();
        typeof(FieldCharacter).GetField("spriteHandler", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(fc, spriteHandler);

        UnitBase uBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        typeof(UnitBase).GetField("unitName", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(uBase, name);
        typeof(UnitBase).GetField("vitality", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(uBase, 10);

        Unit unit = new Unit(uBase);
        typeof(FieldCharacter).GetField("unit", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(fc, unit);
        typeof(FieldCharacter).GetProperty("UnitHP", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(fc, unit.vitality);

        GameObject tileObj = Track(new GameObject($"Tile_{gridPos.x}_{gridPos.y}"));
        OverlayTile tile = tileObj.AddComponent<OverlayTile>();
        tile.gridLocation = gridPos;
        typeof(FieldCharacter).GetField("tilePosition", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(fc, tile);

        return fc;
    }

    [Test]
    public void FormationBanner_LeftClickSelectsPlayerUnits_RightClickIssuesRankMatchedAttack()
    {
        GameObject mcObj = Track(new GameObject("MouseController"));
        MouseController mc = mcObj.AddComponent<MouseController>();
        MouseController.i = mc;

        FieldCharacter pLeft = CreateUnit("P_Left", true, new Vector2Int(0, 0));
        FieldCharacter pRight = CreateUnit("P_Right", true, new Vector2Int(4, 0));
        FieldCharacter eLeft = CreateUnit("E_Left", false, new Vector2Int(0, 5));
        FieldCharacter eRight = CreateUnit("E_Right", false, new Vector2Int(4, 5));

        GameObject canvasObj = Track(new GameObject("Canvas", typeof(Canvas)));
        FormationBanner playerBanner = FormationBanner.Create(canvasObj.transform);
        FormationBanner enemyBanner = FormationBanner.Create(canvasObj.transform);

        playerBanner.UpdateFormation(true, "Army", new List<FieldCharacter> { pLeft, pRight });
        enemyBanner.UpdateFormation(false, "Enemy Line", new List<FieldCharacter> { eLeft, eRight });

        playerBanner.OnPointerClick(new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left });
        var selected = (List<FieldCharacter>)typeof(MouseController)
            .GetField("selectedCharacters", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(mc);
        Assert.AreEqual(2, selected.Count);

        enemyBanner.OnPointerClick(new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Right });

        Assert.IsNotNull(pLeft.AttackTarget);
        Assert.IsNotNull(pRight.AttackTarget);
        Assert.AreNotEqual(pLeft.AttackTarget, pRight.AttackTarget);
    }

    [Test]
    public void FormationBanner_UpdatesBackgroundXFillWithAverageFatigue_WhileLabelRemainsStatic()
    {
        FieldCharacter u1 = CreateUnit("U1", true, new Vector2Int(0, 0));
        FieldCharacter u2 = CreateUnit("U2", true, new Vector2Int(1, 0));
        u1.ConsumeFatigue(20f); // 80%
        u2.ConsumeFatigue(60f); // 40% -> average 60% (0.6)

        GameObject canvasObj = Track(new GameObject("Canvas", typeof(Canvas)));
        FormationBanner banner = FormationBanner.Create(canvasObj.transform);
        banner.UpdateFormation(true, "Line", new List<FieldCharacter> { u1, u2 });

        Transform fillTransform = banner.transform.Find("BackgroundFill");
        Transform labelTransform = banner.transform.Find("Label");
        Assert.IsNotNull(fillTransform);
        Assert.IsNotNull(labelTransform);

        RectTransform fillRt = fillTransform.GetComponent<RectTransform>();
        RectTransform labelRt = labelTransform.GetComponent<RectTransform>();
        UnityEngine.UI.Image fillImg = fillTransform.GetComponent<UnityEngine.UI.Image>();

        Assert.AreEqual(0.6f, fillRt.anchorMax.x, 0.01f);
        Assert.Greater(fillImg.color.b, fillImg.color.r, "Ally banner fill should be blue.");
        Assert.AreEqual(Vector2.one, labelRt.anchorMax, "Text overlay anchors should remain static.");
        Assert.AreEqual(Vector2.zero, labelRt.anchorMin, "Text overlay anchors should remain static.");
    }

    [Test]
    public void FormationBanner_WaveringFormationNearBreaking_FlashesLabelWhite()
    {
        FieldCharacter u1 = CreateUnit("U1", true, new Vector2Int(0, 0));
        FieldCharacter u2 = CreateUnit("U2", true, new Vector2Int(1, 0));

        GameObject canvasObj = Track(new GameObject("Canvas", typeof(Canvas)));
        FormationBanner banner = FormationBanner.Create(canvasObj.transform);
        banner.UpdateFormation(true, "Line", new List<FieldCharacter> { u1, u2 });

        TMPro.TMP_Text label = banner.transform.Find("Label").GetComponent<TMPro.TMP_Text>();
        Assert.IsFalse(banner.IsWaveringNearBreaking());
        banner.RefreshLabelFlash(0f);
        Assert.AreEqual(Color.white, label.color);

        // Drop morale to 20% (10 / 50) without shattering -> wavering near breaking
        u1.ApplyMoraleLoss(40f, Vector2Int.zero);
        u2.ApplyMoraleLoss(40f, Vector2Int.zero);
        Assert.IsTrue(banner.IsWaveringNearBreaking());

        banner.RefreshLabelFlash(0f);
        Color atZero = label.color;
        banner.RefreshLabelFlash(1f / 6f); // peak of PingPong(time * 6, 1)
        Color atPeak = label.color;

        Assert.Less(atZero.a, 1f);
        Assert.AreEqual(Color.white, atPeak);
    }

    [Test]
    public void CheckForCloseTargetClash_StopsMovingEnemyAndLocksBothIntoMeleeCombat()
    {
        FieldCharacter playerUnit = CreateUnit("Player", true, new Vector2Int(2, 2));
        FieldCharacter enemyUnit = CreateUnit("Enemy", false, new Vector2Int(2, 3));

        typeof(FieldCharacter).GetField("attackTarget", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.SetValue(playerUnit, enemyUnit);
        typeof(FieldCharacter).GetProperty("CurrentBehavior", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.SetValue(playerUnit, FieldCharacter.BehaviorState.Moving);
        typeof(FieldCharacter).GetProperty("CurrentBehavior", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.SetValue(enemyUnit, FieldCharacter.BehaviorState.Moving);

        playerUnit.CheckForCloseTargetClash();

        Assert.AreNotEqual(FieldCharacter.BehaviorState.Moving, playerUnit.CurrentBehavior);
        Assert.AreNotEqual(FieldCharacter.BehaviorState.Moving, enemyUnit.CurrentBehavior);
        Assert.AreSame(playerUnit, enemyUnit.AttackTarget);
    }
}
