using System.Collections.Generic;
using UnityEngine;

public class EnableUnitRecruitmentEffect : GenericTurnEndEffect
{
    [SerializeField] List<UnitRecruitmentCapability> allowedUnitRecruitment;

    public override void OnEndTurnEffect(MapCity ownerCity)
    {
        foreach(var recruitableUnit in allowedUnitRecruitment)
        {
            if (!ownerCity.recruitableUnits.Contains(recruitableUnit))
            {
                ownerCity.recruitableUnits.Add(recruitableUnit);
            }
        }
    }
}

/// <summary>
/// The recruit limit and unitbase for unit recruitment
/// </summary>
[System.Serializable]
public struct UnitRecruitmentCapability
{
    [SerializeField] UnitBase unitBase;
    [SerializeField] int recruitmentCap; //how many can be recruited per turn

    public UnitBase UnitBase => unitBase;
    public int RecruitmentCap => recruitmentCap;

    public UnitRecruitmentCapability(UnitBase unitBase, int recruitmentCap)
    {
        this.unitBase = unitBase;
        this.recruitmentCap = recruitmentCap;
    }
}