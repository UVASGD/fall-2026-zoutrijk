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
}
