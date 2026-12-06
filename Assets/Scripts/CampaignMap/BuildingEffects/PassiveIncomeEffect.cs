using UnityEngine;

[System.Serializable]
public class PassiveIncomeEffect : GenericTurnEndEffect
{
    [SerializeField] int passiveIncome;
    public override void OnEndTurnEffect(MapCity ownerCity)
    {
        if (ownerCity == null || ownerCity.owner == null)
        {
            return;
        }

        int adminStat = ownerCity.Governor != null && ownerCity.Governor.AssociatedGeneral != null
            ? ownerCity.Governor.AssociatedGeneral.GetStatType(StatType.Administration)
            : 0;

        float multiplier = Mathf.Max(0f, 1f + adminStat * ZUtilities.ADMINISTRATION_TAX_INCOME_MULTIPLIER);
        int finalIncome = Mathf.RoundToInt(passiveIncome * multiplier);
        ownerCity.owner.IncrementMoney(finalIncome);
    }
}