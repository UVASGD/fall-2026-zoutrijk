using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class PrisonerDispositionTests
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
        BattleUI.i = null;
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

    private (BattleUI ui, GameObject panel, GameObject prisonerMenu, TMP_Text statusText, Button ransomBtn, Button releaseBtn, Button executeBtn) CreateBattleUIHarness()
    {
        GameObject uiObj = Track(new GameObject("BattleUI"));
        BattleUI ui = uiObj.AddComponent<BattleUI>();

        GameObject panel = Track(new GameObject("BattleResultsPanel"));
        panel.SetActive(false);
        GameObject prisonerMenu = Track(new GameObject("PrisonerDispositionMenu"));
        prisonerMenu.SetActive(false);

        TMP_Text titleText = Track(new GameObject("Title")).AddComponent<TextMeshProUGUI>();
        TMP_Text summaryText = Track(new GameObject("Summary")).AddComponent<TextMeshProUGUI>();
        TMP_Text statusText = Track(new GameObject("Status")).AddComponent<TextMeshProUGUI>();
        Button returnBtn = Track(new GameObject("ReturnBtn")).AddComponent<Button>();
        Button ransomBtn = Track(new GameObject("RansomBtn")).AddComponent<Button>();
        Button releaseBtn = Track(new GameObject("ReleaseBtn")).AddComponent<Button>();
        Button executeBtn = Track(new GameObject("ExecuteBtn")).AddComponent<Button>();

        SetPrivateField(ui, "battleResultsPanel", panel);
        SetPrivateField(ui, "battleResultsTitleText", titleText);
        SetPrivateField(ui, "battleResultsSummaryText", summaryText);
        SetPrivateField(ui, "returnToCampaignButton", returnBtn);
        SetPrivateField(ui, "prisonerDispositionMenu", prisonerMenu);
        SetPrivateField(ui, "prisonerDispositionStatusText", statusText);
        SetPrivateField(ui, "ransomPrisonersButton", ransomBtn);
        SetPrivateField(ui, "releasePrisonersButton", releaseBtn);
        SetPrivateField(ui, "executePrisonersButton", executeBtn);

        return (ui, panel, prisonerMenu, statusText, ransomBtn, releaseBtn, executeBtn);
    }

    private (CampaignMapManager mgr, MapFaction player, General general) CreateCampaignHarness()
    {
        GameObject mgrObj = Track(new GameObject("CampaignManager"));
        CampaignMapManager mgr = mgrObj.AddComponent<CampaignMapManager>();
        SetPrivateField(mgr, "fieldArmies", new List<FieldArmy>());
        SetPrivateField(mgr, "cities", new List<MapCity>());

        MapFactionBase fBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        fBase.name = "BRE";
        SetPrivateField(fBase, "factionTag", "BRE");
        MapFaction player = new MapFaction(fBase);
        player.SetCurrency(0);
        SetPrivateField(mgr, "playerFaction", player);

        General general = Track(ScriptableObject.CreateInstance<General>());
        general.name = "TestGeneral";
        SetPrivateField(general, "givenName", "Test");
        return (mgr, player, general);
    }

    [Test]
    public void ShowBattleResults_DisplaysPrisonerMenuOnlyOnVictoryWithPrisoners_AndUpdatesSelection()
    {
        (BattleUI ui, GameObject panel, GameObject prisonerMenu, TMP_Text statusText, Button ransomBtn, Button releaseBtn, Button executeBtn) = CreateBattleUIHarness();

        BattleOutcomeData noPrisoners = new BattleOutcomeData
        {
            hasOutcome = true,
            playerVictory = true,
            prisonersCaptured = 0
        };
        ui.ShowBattleResults(noPrisoners);
        Assert.IsTrue(panel.activeSelf);
        Assert.IsFalse(prisonerMenu.activeSelf);

        BattleOutcomeData victoryWithPrisoners = new BattleOutcomeData
        {
            hasOutcome = true,
            playerVictory = true,
            prisonersCaptured = 4
        };
        ui.ShowBattleResults(victoryWithPrisoners);
        Assert.IsTrue(prisonerMenu.activeSelf);
        Assert.AreEqual(PrisonerDisposition.Ransom, victoryWithPrisoners.prisonerDisposition);
        Assert.IsFalse(ransomBtn.interactable);
        Assert.IsTrue(releaseBtn.interactable);
        Assert.IsTrue(executeBtn.interactable);

        releaseBtn.onClick.Invoke();
        Assert.AreEqual(PrisonerDisposition.Release, victoryWithPrisoners.prisonerDisposition);
        Assert.IsFalse(releaseBtn.interactable);
        Assert.IsTrue(ransomBtn.interactable);
        StringAssert.Contains("Release 4 prisoners", statusText.text);

        executeBtn.onClick.Invoke();
        Assert.AreEqual(PrisonerDisposition.Execute, victoryWithPrisoners.prisonerDisposition);
        Assert.IsFalse(executeBtn.interactable);
        StringAssert.Contains("Execute 4 prisoners", statusText.text);
    }

    [Test]
    public void ApplyBattleOutcome_AppliesChosenPrisonerDisposition()
    {
        (CampaignMapManager mgr, MapFaction player, General general) = CreateCampaignHarness();
        MethodInfo applyOutcome = typeof(CampaignMapManager).GetMethod("ApplyBattleOutcome", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(applyOutcome);

        GameObject messengerObj = Track(new GameObject("Messenger"));
        BattleMapMessenger messenger = messengerObj.AddComponent<BattleMapMessenger>();
        messenger.battleContext = new BattleContext(general, null, 1, 1, true);

        // Release: 0 gold, +2 RespectOfPrisoners
        messenger.battleOutcome = new BattleOutcomeData
        {
            hasOutcome = true,
            playerVictory = true,
            prisonersCaptured = 4,
            prisonerDisposition = PrisonerDisposition.Release
        };
        applyOutcome.Invoke(mgr, new object[] { messenger });
        Assert.AreEqual(0, player.CurrentCurrency);
        Assert.AreEqual(2, general.GetTraitPoints(TraitIDs.RespectOfPrisoners));

        // Execute: 0 gold, -2 RespectOfPrisoners (back to 0)
        messenger.battleOutcome = new BattleOutcomeData
        {
            hasOutcome = true,
            playerVictory = true,
            prisonersCaptured = 4,
            prisonerDisposition = PrisonerDisposition.Execute
        };
        applyOutcome.Invoke(mgr, new object[] { messenger });
        Assert.AreEqual(0, player.CurrentCurrency);
        Assert.AreEqual(0, general.GetTraitPoints(TraitIDs.RespectOfPrisoners));

        // Ransom: 4 * 25 = 100 gold, +1 RespectOfPrisoners
        messenger.battleOutcome = new BattleOutcomeData
        {
            hasOutcome = true,
            playerVictory = true,
            prisonersCaptured = 4,
            prisonerDisposition = PrisonerDisposition.Ransom
        };
        applyOutcome.Invoke(mgr, new object[] { messenger });
        Assert.AreEqual(100, player.CurrentCurrency);
        Assert.AreEqual(1, general.GetTraitPoints(TraitIDs.RespectOfPrisoners));
    }

    [Test]
    public void ApplyBattleOutcome_ReleasePrisoners_ReturnsThemToNearestEnemyCityRecruitablePopulation()
    {
        (CampaignMapManager mgr, MapFaction player, General general) = CreateCampaignHarness();

        MapFactionBase enemyBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        enemyBase.name = "ENM";
        SetPrivateField(enemyBase, "factionTag", "ENM");
        MapFaction enemy = new MapFaction(enemyBase);

        Dictionary<string, MapFaction> factionDict = new Dictionary<string, MapFaction>
        {
            { "BRE", player },
            { "ENM", enemy }
        };
        SetPrivateField(mgr, "factionDictionary", factionDict);

        MapCity CreateCity(string cityName, MapFaction owner, Vector2 pos, int initialPop)
        {
            GameObject cityObj = Track(new GameObject(cityName));
            cityObj.transform.position = pos;
            MapCity city = cityObj.AddComponent<MapCity>();
            city.cityName = cityName;
            city.setOwner(owner);
            city.SetRecruitablePopulation(initialPop);
            return city;
        }

        MapCity playerCity = CreateCity("PlayerCity", player, new Vector2(0f, 0f), 10);
        MapCity nearEnemyCity = CreateCity("NearEnemyCity", enemy, new Vector2(2f, 0f), 10);
        MapCity farEnemyCity = CreateCity("FarEnemyCity", enemy, new Vector2(20f, 0f), 10);
        SetPrivateField(mgr, "cities", new List<MapCity> { playerCity, nearEnemyCity, farEnemyCity });

        MethodInfo applyOutcome = typeof(CampaignMapManager).GetMethod("ApplyBattleOutcome", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(applyOutcome);

        GameObject messengerObj = Track(new GameObject("Messenger"));
        BattleMapMessenger messenger = messengerObj.AddComponent<BattleMapMessenger>();
        messenger.battleContext = new BattleContext(general, null, 1, 1, true);
        messenger.enemyFactionTag = "ENM";
        messenger.battleWorldPosition = new Vector2(1f, 0f);
        messenger.battleOutcome = new BattleOutcomeData
        {
            hasOutcome = true,
            playerVictory = true,
            prisonersCaptured = 7,
            prisonerDisposition = PrisonerDisposition.Release
        };

        applyOutcome.Invoke(mgr, new object[] { messenger });

        Assert.AreEqual(10, playerCity.recruitablePopulation);
        Assert.AreEqual(17, nearEnemyCity.recruitablePopulation);
        Assert.AreEqual(10, farEnemyCity.recruitablePopulation);
    }
}
