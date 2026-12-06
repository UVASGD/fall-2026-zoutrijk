using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class SpeechStitcherTests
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

    private void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"Field '{fieldName}' not found on {target.GetType().Name}");
        field.SetValue(target, value);
    }

    private SpeechSnippet CreateSnippet(SnippetType type, float chance, bool exclusive, params string[] lines)
    {
        SpeechSnippet snippet = Track(ScriptableObject.CreateInstance<SpeechSnippet>());
        SetPrivateField(snippet, "snippetType", type);
        SetPrivateField(snippet, "snippetChance", chance);
        SetPrivateField(snippet, "exclusiveSpeech", exclusive);
        SetPrivateField(snippet, "snippetText", new List<string>(lines));
        SetPrivateField(snippet, "conditions", new List<SnippetCondition>());
        return snippet;
    }

    [Test]
    public void StitchSpeeches_ExclusiveSnippetTriggered_IsOnlySnippetInSpeech()
    {
        GameObject obj = Track(new GameObject("SpeechStitcher"));
        SpeechStitcher stitcher = obj.AddComponent<SpeechStitcher>();

        SpeechSnippet exclusive = CreateSnippet(SnippetType.Body, 1.0f, true, "Only this line.");
        SpeechSnippet body1 = CreateSnippet(SnippetType.Body, 1.0f, false, "Body line 1.");
        SpeechSnippet intro1 = CreateSnippet(SnippetType.Intro, 1.0f, false, "Intro 1.");
        SpeechSnippet intro2 = CreateSnippet(SnippetType.Intro, 1.0f, false, "Intro 2.");

        List<string> result = stitcher.StitchSpeeches(
            new[] { exclusive, body1, intro1, intro2 },
            new BattleContext(null, null, 1, 1, true));

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual("Only this line.", result[0]);
    }

    [Test]
    public void StitchSpeeches_ExclusiveSnippetFailsChance_ExcludedFromNormalSpeech()
    {
        GameObject obj = Track(new GameObject("SpeechStitcher"));
        SpeechStitcher stitcher = obj.AddComponent<SpeechStitcher>();

        SpeechSnippet exclusive = CreateSnippet(SnippetType.Body, 0.0f, true, "Should not appear.");
        SpeechSnippet body1 = CreateSnippet(SnippetType.Body, 1.0f, false, "Normal body line.");

        List<string> result = stitcher.StitchSpeeches(
            new[] { exclusive, body1 },
            new BattleContext(null, null, 1, 1, true));

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual("Normal body line.", result[0]);
    }

    [Test]
    public void HasTraitLevel_RespectsSign_ForNegativeAndPositiveThresholds()
    {
        TraitDB.Init();
        General highOration = Track(ScriptableObject.CreateInstance<General>());
        highOration.AddTraitPoints(TraitIDs.SpeakingAbility, 3);

        General lowOration = Track(ScriptableObject.CreateInstance<General>());
        lowOration.AddTraitPoints(TraitIDs.SpeakingAbility, -1);

        General noOration = Track(ScriptableObject.CreateInstance<General>());

        TraitBuilder lowReq = new TraitBuilder { traitName = TraitIDs.SpeakingAbility, traitPoints = -1 };
        TraitBuilder highReq = new TraitBuilder { traitName = TraitIDs.SpeakingAbility, traitPoints = 1 };

        Assert.IsFalse(highOration.HasTraitLevel(lowReq), "Positive trait level should not satisfy negative threshold.");
        Assert.IsTrue(highOration.HasTraitLevel(highReq));

        Assert.IsTrue(lowOration.HasTraitLevel(lowReq));
        Assert.IsFalse(lowOration.HasTraitLevel(highReq));

        Assert.IsFalse(noOration.HasTraitLevel(lowReq));
        Assert.IsFalse(noOration.HasTraitLevel(highReq));
    }

    [Test]
    public void UndefeatedGeneralCondition_PassesForZeroDefeatsWithVictory_FailsAfterDefeat()
    {
        General general = Track(ScriptableObject.CreateInstance<General>());
        UndefeatedGeneralCondition condition = new UndefeatedGeneralCondition();
        BattleContext context = new BattleContext(general, null, 10, 10, true);

        // Brand-new general (0 victories, 0 defeats) fails when requireAtLeastOneVictory is true
        Assert.IsFalse(condition.OnCauseCheck(context));

        general.Scorecard.victories = 2;
        general.Scorecard.battlesFought = 2;
        Assert.IsTrue(condition.OnCauseCheck(context));

        general.Scorecard.defeats = 1;
        general.Scorecard.battlesFought = 3;
        Assert.IsFalse(condition.OnCauseCheck(context));
    }

    [Test]
    public void RelativeNumbersSnippet_Outnumbered130Percent_TriggersAt1Point3()
    {
        RelativeNumbersSnippet condition = new RelativeNumbersSnippet();
        SetPrivateField(condition, "ratioThreshold", 1.3f);

        BattleContext outnumbered = new BattleContext(null, null, 100, 130, true);
        Assert.AreEqual(1.3f, outnumbered.relativeStrength, 0.001f);
        Assert.IsTrue(condition.OnCauseCheck(outnumbered));

        BattleContext outnumbering = new BattleContext(null, null, 130, 100, true);
        Assert.IsFalse(condition.OnCauseCheck(outnumbering));
    }
}
