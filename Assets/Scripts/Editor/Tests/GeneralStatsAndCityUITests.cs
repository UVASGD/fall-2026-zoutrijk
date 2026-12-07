using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;

public class GeneralStatsAndCityUITests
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

    private void SetPrivateProperty(object target, string propName, object value)
    {
        PropertyInfo prop = target.GetType().GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.IsNotNull(prop, $"Property '{propName}' not found on {target.GetType().Name}");
        prop.SetValue(target, value);
    }

    [Test]
    public void CityPanel_DisplaysCurrentGovernor_AndNoneWhenUnassigned()
    {
        GameObject panelObj = Track(new GameObject("CityPanel"));
        CityPanel cityPanel = panelObj.AddComponent<CityPanel>();

        GameObject graphicsParent = Track(new GameObject("GraphicsParent"));
        graphicsParent.transform.SetParent(panelObj.transform, false);
        TextMeshProUGUI cityNameText = Track(new GameObject("CityName")).AddComponent<TextMeshProUGUI>();
        TextMeshProUGUI popText = Track(new GameObject("PopText")).AddComponent<TextMeshProUGUI>();
        TextMeshProUGUI govText = Track(new GameObject("GovText")).AddComponent<TextMeshProUGUI>();
        GameObject buildingParent = Track(new GameObject("BuildingParent"));

        SetPrivateField(cityPanel, "graphicsParent", graphicsParent);
        SetPrivateField(cityPanel, "cityName", cityNameText);
        SetPrivateField(cityPanel, "cityRecruitablePopulation", popText);
        SetPrivateField(cityPanel, "governorText", govText);
        SetPrivateField(cityPanel, "buildingIconParent", buildingParent.transform);

        GameObject cityObj = Track(new GameObject("City"));
        MapCity city = cityObj.AddComponent<MapCity>();
        city.cityName = "Zoutrijk";
        city.buildings = new List<CityBuilding>();
        city.availableToBuildBuildings = new List<CityBuilding>();
        city.recruitableUnits = new List<UnitRecruitmentCapability>();

        cityPanel.RefreshPanelData(city);
        Assert.AreEqual("Governor: None", govText.text);

        Noble noble = Track(ScriptableObject.CreateInstance<Noble>());
        SetPrivateField(noble, "nobleName", "Lord Willem");
        General general = Track(ScriptableObject.CreateInstance<General>());
        SetPrivateField(general, "givenName", "Willem");
        SetPrivateField(noble, "associatedGeneral", general);
        city.SetGovernor(noble);

        cityPanel.RefreshPanelData(city);
        Assert.IsTrue(govText.text.Contains("Willem"));
        Assert.IsTrue(govText.text.Contains("Admin:"));
    }

    [Test]
    public void TextHoverTrigger_DisablingHoveredPanelHidesTooltip()
    {
        GameObject tooltipObj = Track(new GameObject("Tooltip"));
        TextMeshProUGUI tooltipText = Track(new GameObject("TooltipText")).AddComponent<TextMeshProUGUI>();
        TextHover textHover = tooltipObj.AddComponent<TextHover>();
        SetPrivateField(textHover, "hoverParent", tooltipObj);
        SetPrivateField(textHover, "tooltipText", tooltipText);
        tooltipObj.SetActive(false);
        tooltipObj.SetActive(true);

        GameObject panelObj = Track(new GameObject("CityBuildingPanel"));
        GameObject graphicsParent = Track(new GameObject("CityBuildingGraphics"));
        graphicsParent.transform.SetParent(panelObj.transform, false);
        TextHoverTrigger trigger = Track(new GameObject("BuildingIcon")).AddComponent<TextHoverTrigger>();
        trigger.transform.SetParent(graphicsParent.transform, false);

        trigger.OnPointerEnter(null);
        Assert.IsTrue(tooltipObj.activeSelf);

        graphicsParent.SetActive(false);

        Assert.IsFalse(tooltipObj.activeSelf);
    }

    [Test]
    public void TextHover_PositionCorrectionKeepsTooltipOnscreenAndResetsNearCenter()
    {
        MethodInfo getScreenCorrection = typeof(TextHover).GetMethod(
            "GetScreenCorrection",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(getScreenCorrection);
        Vector2 screenSize = new Vector2(1920f, 1080f);

        Vector2 edgeCorrection = (Vector2)getScreenCorrection.Invoke(
            null,
            new object[] { new Rect(1800f, 800f, 300f, 150f), screenSize, 8f });
        Vector2 centerCorrection = (Vector2)getScreenCorrection.Invoke(
            null,
            new object[] { new Rect(800f, 450f, 300f, 150f), screenSize, 8f });

        Assert.AreEqual(new Vector2(-188f, 0f), edgeCorrection);
        Assert.AreEqual(Vector2.zero, centerCorrection);
    }

    [Test]
    public void TextHover_ShowTooltipMovesHoverParentToFront()
    {
        GameObject controllerObj = Track(new GameObject("TextHoverController"));
        TextHover textHover = controllerObj.AddComponent<TextHover>();
        GameObject parentObj = Track(new GameObject("TooltipContainer"));
        GameObject hoverParent = Track(new GameObject("HoverParent"));
        hoverParent.transform.SetParent(parentObj.transform, false);
        Track(new GameObject("LaterSibling")).transform.SetParent(parentObj.transform, false);
        TextMeshProUGUI tooltipText = Track(new GameObject("TooltipText")).AddComponent<TextMeshProUGUI>();
        SetPrivateField(textHover, "hoverParent", hoverParent);
        SetPrivateField(textHover, "tooltipText", tooltipText);

        textHover.ShowTooltip("Tooltip");

        Assert.AreEqual(parentObj.transform.childCount - 1, hoverParent.transform.GetSiblingIndex());
    }

    [Test]
    public void OpenContextMenu_DoesNotOpenProvinceDetails_WhenRightClickingRegion()
    {
        GameObject mgrObj = Track(new GameObject("CampaignManager"));
        CampaignMapManager mgr = mgrObj.AddComponent<CampaignMapManager>();

        GameObject uiObj = Track(new GameObject("CampaignUI"));
        CampaignUI ui = uiObj.AddComponent<CampaignUI>();

        GameObject regionMenuObj = Track(new GameObject("RegionDetailsMenu"));
        RegionDetailsMenu regionMenu = regionMenuObj.AddComponent<RegionDetailsMenu>();
        GameObject regionGraphics = Track(new GameObject("RegionGraphics"));
        regionGraphics.SetActive(false);
        SetPrivateField(regionMenu, "graphicsParent", regionGraphics);

        GameObject cityPanelObj = Track(new GameObject("CityPanel"));
        CityPanel cityPanel = cityPanelObj.AddComponent<CityPanel>();
        GameObject charViewerObj = Track(new GameObject("CharacterViewer"));
        CharacterViewer charViewer = charViewerObj.AddComponent<CharacterViewer>();
        SetPrivateField(charViewer, "graphicsParent", Track(new GameObject("CharGraphics")));

        SetPrivateField(ui, "regionDetails", regionMenu);
        SetPrivateField(ui, "cityPanel", cityPanel);
        SetPrivateField(ui, "characterViewer", charViewer);
        SetPrivateField(mgr, "campaignUI", ui);

        GameObject regionObj = Track(new GameObject("Province"));
        regionObj.AddComponent<SpriteRenderer>();
        Region region = regionObj.AddComponent<Region>();

        MethodInfo openContextMethod = typeof(CampaignMapManager).GetMethod("OpenContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(openContextMethod);
        openContextMethod.Invoke(mgr, new object[] { null, null, region });

        Assert.IsFalse(regionGraphics.activeSelf, "Right-clicking a province should not open the generic province view.");
    }

    [Test]
    public void PassiveIncomeEffect_ScalesTaxRevenueWithGovernorAdministration()
    {
        MapFactionBase fBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        MapFaction faction = new MapFaction(fBase);
        faction.SetCurrency(0);

        GameObject cityObj = Track(new GameObject("TaxCity"));
        MapCity city = cityObj.AddComponent<MapCity>();
        SetPrivateProperty(city, "owner", faction);

        PassiveIncomeEffect taxEffect = new PassiveIncomeEffect();
        SetPrivateField(taxEffect, "passiveIncome", 100);

        // Baseline without governor -> 100
        taxEffect.OnEndTurnEffect(city);
        Assert.AreEqual(100, faction.CurrentCurrency);

        // With governor having Administration = 3 -> +30% = 130
        faction.SetCurrency(0);
        General govGeneral = Track(ScriptableObject.CreateInstance<General>());
        TraitController tc = new TraitController();
        TraitDefinition def = Track(ScriptableObject.CreateInstance<TraitDefinition>());
        TraitLevel lvl = new TraitLevel
        {
            requiredPoints = 1,
            Modifiers = new List<StatModifier>
            {
                new StatModifier { Stat = StatType.Administration, Value = 3 }
            }
        };
        def.levels = new List<TraitLevel> { lvl };
        tc.activeTraits["admin_test"] = new Trait(def, 1);
        SetPrivateField(govGeneral, "traitController", tc);

        Noble governor = Track(ScriptableObject.CreateInstance<Noble>());
        SetPrivateField(governor, "associatedGeneral", govGeneral);
        city.SetGovernor(governor);

        taxEffect.OnEndTurnEffect(city);
        Assert.AreEqual(130, faction.CurrentCurrency);
    }

    [Test]
    public void FieldCharacter_AppliesDisciplineRespectAndEnemyDreadModifiers()
    {
        GameObject charObj = Track(new GameObject("TestCharacter"));
        FieldCharacter fc = charObj.AddComponent<FieldCharacter>();

        UnitBase unitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        SetPrivateField(unitBase, "morale", 5);
        SetPrivateField(fc, "unit", new Unit(unitBase));

        // Discipline 4 (+20% morale), Enemy Dread 2 (-10% morale) => net +10% on 50 = 55
        // Respect 4 (+20% attack) => 1.2x
        fc.ApplyGeneralStatModifiers(discipline: 4, respect: 4, enemyDread: 2);

        Assert.AreEqual(55f, fc.MaxMorale, 0.01f);
        Assert.AreEqual(55f, fc.CurrentMorale, 0.01f);
        Assert.AreEqual(1.2f, fc.AttackDamageMultiplier, 0.001f);
    }

    [Test]
    public void RecruitablePopulationEffect_IncreasesPopulation_AndRespectsOptionalCap()
    {
        GameObject cityObj = Track(new GameObject("PopCity"));
        MapCity city = cityObj.AddComponent<MapCity>();
        city.SetRecruitablePopulation(4);

        RecruitablePopulationEffect uncappedEffect = new RecruitablePopulationEffect();
        SetPrivateField(uncappedEffect, "populationIncrease", 3);
        uncappedEffect.OnEndTurnEffect(city);
        Assert.AreEqual(7, city.recruitablePopulation);

        RecruitablePopulationEffect cappedEffect = new RecruitablePopulationEffect();
        SetPrivateField(cappedEffect, "populationIncrease", 5);
        SetPrivateField(cappedEffect, "maxPopulationCap", 10);
        cappedEffect.OnEndTurnEffect(city);
        Assert.AreEqual(10, city.recruitablePopulation);

        cappedEffect.OnEndTurnEffect(city);
        Assert.AreEqual(10, city.recruitablePopulation);
    }

    [Test]
    public void GeneralStats_AreClampedBetweenZeroAndTen()
    {
        General general = Track(ScriptableObject.CreateInstance<General>());
        TraitController tc = new TraitController();

        TraitDefinition highDef = Track(ScriptableObject.CreateInstance<TraitDefinition>());
        highDef.levels = new List<TraitLevel>
        {
            new TraitLevel
            {
                requiredPoints = 1,
                Modifiers = new List<StatModifier>
                {
                    new StatModifier { Stat = StatType.Discipline, Value = 15 },
                    new StatModifier { Stat = StatType.Dread, Value = -4 }
                }
            }
        };
        tc.activeTraits["stat_clamp_test"] = new Trait(highDef, 1);
        SetPrivateField(general, "traitController", tc);

        Assert.AreEqual(10, general.GetStatType(StatType.Discipline), "Stats above 10 should clamp to 10.");
        Assert.AreEqual(0, general.GetStatType(StatType.Dread), "Negative stats should clamp to 0.");

        GameObject charObj = Track(new GameObject("ClampCharacter"));
        FieldCharacter fc = charObj.AddComponent<FieldCharacter>();
        UnitBase unitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        SetPrivateField(unitBase, "morale", 5);
        SetPrivateField(fc, "unit", new Unit(unitBase));

        fc.ApplyGeneralStatModifiers(discipline: 25, respect: 25, enemyDread: -5);
        Assert.AreEqual(75f, fc.MaxMorale, 0.01f, "Discipline should clamp to 10 (+50% morale) and negative enemyDread to 0.");
        Assert.AreEqual(1.5f, fc.AttackDamageMultiplier, 0.001f, "Respect should clamp to 10 (+50% attack).");
    }
}
