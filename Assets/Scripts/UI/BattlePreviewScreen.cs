using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class BattlePreviewScreen : MonoBehaviour
{
    [SerializeField] GameObject GraphicsParent;
    [SerializeField] TMP_Text headerText; //formatted as "Battle of ___"
    [SerializeField] Image attackerGeneral;
    [SerializeField] Image defenderGeneral;
    [SerializeField] TMP_Text atkGenName;
    [SerializeField] TMP_Text defGenName;
    [SerializeField] TMP_Text attackerManpower;
    [SerializeField] TMP_Text defenderManpower;

    [SerializeField] Button FightBattleButton;
    [SerializeField] Button AutoresolveButton;

    private void OnEnable()
    {
        FightBattleButton?.onClick.AddListener(OnFightBattle);
        AutoresolveButton?.onClick.AddListener(OnAutoresolveBattle);
    }

    private void OnDisable()
    {
        FightBattleButton?.onClick.RemoveListener(OnFightBattle);
        AutoresolveButton?.onClick.RemoveListener(OnAutoresolveBattle);
    }

    /// <summary>
    /// Populates the preview screen UI for the coming battle
    /// </summary>
    /// <param name="attacker"></param>
    /// <param name="defender"></param>
    /// <param name="currentRegion"></param>
    public void PopulatePreviewScreen(FieldArmy attacker, FieldArmy defender, Region currentRegion)
    {
        string regionName = currentRegion != null ? currentRegion.RegionName : "the Field";
        headerText.text = $"Battle of {regionName}"; //add "siege of City" logic if this is a city assault

        attackerGeneral.sprite = ResolveGeneralPortrait(attacker.General, attacker.owner);
        defenderGeneral.sprite = ResolveGeneralPortrait(defender.General, defender.owner);
        atkGenName.text = attacker.General != null ? attacker.General.FullName : attacker.name;
        defGenName.text = defender.General != null ? defender.General.FullName : defender.name;

        float attackerManpowerValue = attacker.units.Sum(unit => unit.UnitHealth);
        float defenderManpowerValue = defender.units.Sum(unit => unit.UnitHealth);
        attackerManpower.text = $"{attackerManpowerValue} men";
        defenderManpower.text = $"{defenderManpowerValue} men";
    }

    /// <summary>
    /// Populates the preview screen UI for a siege against a garrisoned city.
    /// </summary>
    public void PopulateSiegePreviewScreen(FieldArmy attacker, MapCity targetCity)
    {
        headerText.text = $"Siege of {targetCity.cityName}";

        attackerGeneral.sprite = ResolveGeneralPortrait(attacker.General, attacker.owner);
        defenderGeneral.sprite = ResolveNobleOrFactionPortrait(targetCity.Governor, targetCity.owner);
        atkGenName.text = attacker.General != null ? attacker.General.FullName : attacker.name;
        defGenName.text = targetCity.Governor != null ? targetCity.Governor.NobleName : $"{targetCity.cityName} Garrison";

        float attackerManpowerValue = attacker.units.Sum(unit => unit.UnitHealth);
        float defenderManpowerValue = targetCity.Garrison.Sum(unit => unit.UnitHealth);
        attackerManpower.text = $"{attackerManpowerValue} men";
        defenderManpower.text = $"{defenderManpowerValue} men";
    }

    private static Sprite ResolveGeneralPortrait(General general, MapFaction owner)
    {
        Noble noble = general != null ? general.noble : null;
        return ResolveNobleOrFactionPortrait(noble, owner);
    }

    private static Sprite ResolveNobleOrFactionPortrait(Noble noble, MapFaction owner)
    {
        if (noble != null && noble.Portrait != null)
        {
            return noble.Portrait;
        }

        return owner != null && owner.fBase != null ? owner.fBase.FactionBanner : null;
    }

    public void ToggleBattleUI(bool enable)
    {
        GraphicsParent.SetActive(enable);
    }

    private void OnFightBattle()
    {
        CampaignMapManager.i.FightPendingBattle();
    }

    private void OnAutoresolveBattle()
    {
        CampaignMapManager.i.AutoresolvePendingBattle();
    }
}