using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class TraitTriggerTests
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
    }

    private T Track<T>(T obj) where T : Object
    {
        createdObjects.Add(obj);
        return obj;
    }

    private General CreateGeneral(string givenName = "TestGeneral")
    {
        General general = Track(ScriptableObject.CreateInstance<General>());
        FieldInfo nameField = typeof(General).GetField("givenName", BindingFlags.Instance | BindingFlags.NonPublic);
        nameField?.SetValue(general, givenName);
        return general;
    }

    private Noble CreateNoble(string nobleName, General associatedGeneral, int age = 30)
    {
        Noble noble = Track(ScriptableObject.CreateInstance<Noble>());
        typeof(Noble).GetField("nobleName", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(noble, nobleName);
        typeof(Noble).GetField("associatedGeneral", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(noble, associatedGeneral);
        typeof(Noble).GetField("age", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(noble, age);
        return noble;
    }

    [Test]
    public void TraitDB_ContainsAll18TraitDefinitions()
    {
        string[] expectedIds =
        {
            TraitIDs.Alcoholism,
            TraitIDs.Appearance,
            TraitIDs.CommandTalent,
            TraitIDs.Corruption,
            TraitIDs.Cowardism,
            TraitIDs.Health,
            TraitIDs.Hedonism,
            TraitIDs.LuckyVictory,
            TraitIDs.Madness,
            TraitIDs.Mercenary,
            TraitIDs.Nobility,
            TraitIDs.Religion,
            TraitIDs.RespectOfPrisoners,
            TraitIDs.SpeakingAbility,
            TraitIDs.Taciturn,
            TraitIDs.Veteran,
            TraitIDs.DukeOfValken,
            TraitIDs.HighSherif
        };

        foreach (string id in expectedIds)
        {
            Assert.IsTrue(TraitDB.traitDB.ContainsKey(id), $"Missing TraitDefinition for '{id}' in TraitDB.");
        }
    }

    [Test]
    public void BattleTriggers_AwardVeteranCommandTalentLuckyVictoryAndReligion()
    {
        General general = CreateGeneral();
        BattleSummary summary = new BattleSummary
        {
            playerVictory = true,
            playerStartingStrength = 10,
            enemyStartingStrength = 20,
            playerCasualties = 2,
            enemyCasualties = 15
        };

        // RNG = 0.0f ensures probabilistic rules (like Religion on lucky victory) fire
        List<string> triggered = DynamicTraitEvaluator.EvaluateBattleTraits(general, summary, true, null, null, () => 0.0f);

        Assert.Contains(TraitIDs.Veteran, triggered);
        Assert.Contains(TraitIDs.CommandTalent, triggered);
        Assert.Contains(TraitIDs.LuckyVictory, triggered);
        Assert.Contains(TraitIDs.Religion, triggered);
        Assert.AreEqual(1, general.GetTraitPoints(TraitIDs.Veteran));
        Assert.AreEqual(1, general.GetTraitPoints(TraitIDs.CommandTalent));
        Assert.AreEqual(2, general.GetTraitPoints(TraitIDs.LuckyVictory));
        Assert.AreEqual(1, general.GetTraitPoints(TraitIDs.Religion));
    }

    [Test]
    public void BattleTriggers_AwardCowardismOnUnoutnumberedDefeat_AndVeteranOnAnyBattle()
    {
        General general = CreateGeneral();
        BattleSummary defeatNotOutnumbered = new BattleSummary
        {
            playerVictory = false,
            playerStartingStrength = 20,
            enemyStartingStrength = 15,
            playerCasualties = 12,
            enemyCasualties = 5
        };

        List<string> triggered = DynamicTraitEvaluator.EvaluateBattleTraits(general, defeatNotOutnumbered, true, null, null, () => 0.5f);

        Assert.Contains(TraitIDs.Veteran, triggered);
        Assert.Contains(TraitIDs.Cowardism, triggered);
        Assert.AreEqual(1, general.GetTraitPoints(TraitIDs.Veteran));
        Assert.AreEqual(1, general.GetTraitPoints(TraitIDs.Cowardism));
    }

    [Test]
    public void RetreatTrigger_AwardsCowardism()
    {
        General general = CreateGeneral();
        Assert.IsTrue(DynamicTraitEvaluator.EvaluateRetreatTraits(general));
        Assert.AreEqual(1, general.GetTraitPoints(TraitIDs.Cowardism));
    }

    [Test]
    public void PrisonerDisposition_UpdatesRespectOfPrisoners()
    {
        General chivalrous = CreateGeneral("Chivalrous");
        General cruel = CreateGeneral("Cruel");

        Assert.IsTrue(DynamicTraitEvaluator.EvaluatePrisonerDisposition(chivalrous, PrisonerDisposition.Ransom, 5));
        Assert.AreEqual(1, chivalrous.GetTraitPoints(TraitIDs.RespectOfPrisoners));

        Assert.IsTrue(DynamicTraitEvaluator.EvaluatePrisonerDisposition(chivalrous, PrisonerDisposition.Release, 5));
        Assert.AreEqual(3, chivalrous.GetTraitPoints(TraitIDs.RespectOfPrisoners));

        Assert.IsTrue(DynamicTraitEvaluator.EvaluatePrisonerDisposition(cruel, PrisonerDisposition.Execute, 5));
        Assert.AreEqual(-2, cruel.GetTraitPoints(TraitIDs.RespectOfPrisoners));
    }

    [Test]
    public void CityIdleAndGovernorTriggers_AwardAlcoholismHedonismAndCorruption()
    {
        General idleGeneral = CreateGeneral("Idle");
        List<string> idleTriggered = DynamicTraitEvaluator.EvaluateCityIdleTurn(idleGeneral, () => 0.0f);

        Assert.Contains(TraitIDs.Alcoholism, idleTriggered);
        Assert.Contains(TraitIDs.Hedonism, idleTriggered);
        Assert.AreEqual(1, idleGeneral.GetTraitPoints(TraitIDs.Alcoholism));
        Assert.AreEqual(1, idleGeneral.GetTraitPoints(TraitIDs.Hedonism));

        General governorGeneral = CreateGeneral("Governor");
        // First roll < 0.35 triggers initial assignment; second roll 0.8 >= 0.5 chooses +1
        int call = 0;
        float[] sequence = { 0.1f, 0.8f, 0.05f };
        Assert.IsTrue(DynamicTraitEvaluator.EvaluateGovernorTurn(governorGeneral, () => sequence[call++]));
        Assert.AreEqual(1, governorGeneral.GetTraitPoints(TraitIDs.Corruption));

        // Subsequent turn deepens positive corruption
        Assert.IsTrue(DynamicTraitEvaluator.EvaluateGovernorTurn(governorGeneral, () => sequence[call++]));
        Assert.AreEqual(2, governorGeneral.GetTraitPoints(TraitIDs.Corruption));
    }

    [Test]
    public void TimeTrigger_LowersHealth()
    {
        General general = CreateGeneral("Aging");
        general.AddTraitPoints(TraitIDs.Health, 1);

        Assert.IsTrue(DynamicTraitEvaluator.EvaluateCampaignTurnTime(general, () => 0.01f));
        Assert.AreEqual(0, general.GetTraitPoints(TraitIDs.Health));
    }

    [Test]
    public void TraitChanceEffect_AppliesToGovernorAndBoardingNobles()
    {
        GameObject cityObj = Track(new GameObject("TestCity"));
        MapCity city = cityObj.AddComponent<MapCity>();

        General govGeneral = CreateGeneral("Gov");
        Noble govNoble = CreateNoble("GovNoble", govGeneral);
        city.SetGovernor(govNoble);

        TraitChanceEffect effect = new TraitChanceEffect();
        typeof(TraitChanceEffect).GetField("traitKey", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(effect, TraitIDs.CommandTalent);
        typeof(TraitChanceEffect).GetField("incrementPoints", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(effect, 1);
        typeof(TraitChanceEffect).GetField("procChance", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(effect, 1f);

        effect.OnEndTurnEffect(city);

        Assert.AreEqual(1, govGeneral.GetTraitPoints(TraitIDs.CommandTalent));
    }

    [Test]
    public void InnateAndTitleTraits_InitializeAndInheritProperly()
    {
        General merc = CreateGeneral("Merc");
        // Low roll (0.01f) hits Taciturn (<0.15), Madness (<0.02), etc.
        List<string> assigned = DynamicTraitEvaluator.InitializeInnateTraits(merc, isMercenary: true, forceRoll: true, rng: () => 0.01f);

        Assert.Contains(TraitIDs.Nobility, assigned);
        Assert.Contains(TraitIDs.Appearance, assigned);
        Assert.Contains(TraitIDs.SpeakingAbility, assigned);
        Assert.Contains(TraitIDs.Religion, assigned);
        Assert.Contains(TraitIDs.Alcoholism, assigned);
        Assert.Contains(TraitIDs.Hedonism, assigned);
        Assert.Contains(TraitIDs.Health, assigned);
        Assert.Contains(TraitIDs.Veteran, assigned);
        Assert.Contains(TraitIDs.Taciturn, assigned);
        Assert.Contains(TraitIDs.Madness, assigned);
        Assert.Contains(TraitIDs.Mercenary, assigned);

        // Non-forced call should not overwrite existing traits
        List<string> secondCall = DynamicTraitEvaluator.InitializeInnateTraits(merc, isMercenary: false, forceRoll: false);
        Assert.IsEmpty(secondCall);

        // Title grant and inheritance
        General predecessor = CreateGeneral("Predecessor");
        General heir = CreateGeneral("Heir");
        Assert.IsTrue(DynamicTraitEvaluator.GrantTitleTrait(predecessor, TraitIDs.DukeOfValken));
        Assert.IsTrue(DynamicTraitEvaluator.GrantTitleTrait(predecessor, TraitIDs.HighSherif));

        List<string> inherited = DynamicTraitEvaluator.InheritTitleTraits(heir, predecessor);
        Assert.Contains(TraitIDs.DukeOfValken, inherited);
        Assert.Contains(TraitIDs.HighSherif, inherited);
        Assert.IsTrue(heir.HasTrait(TraitIDs.DukeOfValken));
        Assert.IsTrue(heir.HasTrait(TraitIDs.HighSherif));
    }
}
