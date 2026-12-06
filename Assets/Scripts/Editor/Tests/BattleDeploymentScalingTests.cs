using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

public class BattleDeploymentScalingTests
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

    [Test]
    public void GetScaledDeploymentZoneSize_ScalesWithArmySizeAndClampsToMap()
    {
        GameObject go = new GameObject("BattleSetupTest");
        createdObjects.Add(go);
        BattleSetup setup = go.AddComponent<BattleSetup>();

        int smallZone = setup.GetScaledDeploymentZoneSize(10, 128, 128);
        int mediumZone = setup.GetScaledDeploymentZoneSize(50, 128, 128);
        int largeZone = setup.GetScaledDeploymentZoneSize(200, 128, 128);
        int clampedZone = setup.GetScaledDeploymentZoneSize(1000, 64, 64);

        Assert.Greater(mediumZone, smallZone);
        Assert.Greater(largeZone, mediumZone);
        Assert.LessOrEqual(clampedZone, 48);
        Assert.GreaterOrEqual(smallZone, 8);
    }
}
