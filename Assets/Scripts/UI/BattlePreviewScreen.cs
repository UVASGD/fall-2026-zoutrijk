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
    [SerializeField] Button RetreatButton;
    [SerializeField] Button ContinueSiegeButton;

    private void OnEnable()
    {
        if (RetreatButton == null && GraphicsParent != null)
        {
            Transform retreatTransform = GraphicsParent.transform.Find("Retreat");
            if (retreatTransform != null)
            {
                RetreatButton = retreatTransform.GetComponent<Button>();
            }
        }

        EnsureContinueSiegeButton();

        FightBattleButton?.onClick.AddListener(OnFightBattle);
        AutoresolveButton?.onClick.AddListener(OnAutoresolveBattle);
        RetreatButton?.onClick.AddListener(OnRetreatBattle);
        ContinueSiegeButton?.onClick.AddListener(OnContinueSiege);
    }

    private void OnDisable()
    {
        FightBattleButton?.onClick.RemoveListener(OnFightBattle);
        AutoresolveButton?.onClick.RemoveListener(OnAutoresolveBattle);
        RetreatButton?.onClick.RemoveListener(OnRetreatBattle);
        ContinueSiegeButton?.onClick.RemoveListener(OnContinueSiege);
    }

    private void EnsureContinueSiegeButton()
    {
        if (ContinueSiegeButton != null || GraphicsParent == null)
        {
            return;
        }

        Transform existing = GraphicsParent.transform.Find("ContinueSiege");
        if (existing != null)
        {
            ContinueSiegeButton = existing.GetComponent<Button>();
            return;
        }

        Button template = RetreatButton != null ? RetreatButton : AutoresolveButton;
        if (template == null)
        {
            return;
        }

        Button clone = Instantiate(template, template.transform.parent);
        clone.name = "ContinueSiege";
        TMP_Text label = clone.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            label.text = "Continue Siege";
        }
        ContinueSiegeButton = clone;
    }

    /// <summary>
    /// Populates the preview screen UI for the coming battle
    /// </summary>
    /// <param name="attacker"></param>
    /// <param name="defender"></param>
    /// <param name="currentRegion"></param>
    public void PopulatePreviewScreen(FieldArmy attacker, FieldArmy defender, Region currentRegion, float extraAttackerManpower = 0f, float extraDefenderManpower = 0f)
    {
        string regionName = currentRegion != null ? currentRegion.RegionName : "the Field";
        headerText.text = $"Battle of {regionName}"; //add "siege of City" logic if this is a city assault

        attackerGeneral.sprite = ResolveGeneralPortrait(attacker.General, attacker.owner);
        defenderGeneral.sprite = ResolveGeneralPortrait(defender.General, defender.owner);
        atkGenName.text = attacker.General != null ? attacker.General.FullName : attacker.name;
        defGenName.text = defender.General != null ? defender.General.FullName : defender.name;

        float attackerManpowerValue = attacker.units.Sum(unit => unit.UnitHealth) + extraAttackerManpower;
        float defenderManpowerValue = defender.units.Sum(unit => unit.UnitHealth) + extraDefenderManpower;
        attackerManpower.text = $"{attackerManpowerValue} men";
        defenderManpower.text = $"{defenderManpowerValue} men";
        SetRetreatInteractable(true);
        SetContinueSiegeVisible(false);
    }

    /// <summary>
    /// Populates the preview screen UI for a siege against a garrisoned city.
    /// </summary>
    public void PopulateSiegePreviewScreen(FieldArmy attacker, MapCity targetCity, bool canRetreat = true, float extraAttackerManpower = 0f, float extraDefenderManpower = 0f)
    {
        int turnsToStarve = targetCity.IsUnderSiege && targetCity.BesiegingArmy == attacker
            ? targetCity.SiegeTurnsRemaining
            : Mathf.Max(1, targetCity.DevelopmentLevel);
        headerText.text = $"Siege of {targetCity.cityName} (Starves in {turnsToStarve} turns)";

        attackerGeneral.sprite = ResolveGeneralPortrait(attacker.General, attacker.owner);
        defenderGeneral.sprite = ResolveNobleOrFactionPortrait(targetCity.Governor, targetCity.owner);
        atkGenName.text = attacker.General != null ? attacker.General.FullName : attacker.name;
        defGenName.text = targetCity.Governor != null ? targetCity.Governor.NobleName : $"{targetCity.cityName} Garrison";

        float attackerManpowerValue = attacker.units.Sum(unit => unit.UnitHealth) + extraAttackerManpower;
        float defenderManpowerValue = targetCity.Garrison.Sum(unit => unit.UnitHealth) + extraDefenderManpower;
        attackerManpower.text = $"{attackerManpowerValue} men";
        defenderManpower.text = $"{defenderManpowerValue} men";
        SetRetreatInteractable(canRetreat);
        SetContinueSiegeVisible(canRetreat);
    }

    public void SetContinueSiegeVisible(bool visible)
    {
        EnsureContinueSiegeButton();
        if (ContinueSiegeButton != null)
        {
            ContinueSiegeButton.gameObject.SetActive(visible);
            ContinueSiegeButton.interactable = visible;
        }
    }

    public void SetRetreatInteractable(bool canRetreat)
    {
        if (RetreatButton != null)
        {
            RetreatButton.interactable = canRetreat;
        }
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

    private void OnRetreatBattle()
    {
        CampaignMapManager.i.RetreatPendingBattle();
    }

    private void OnContinueSiege()
    {
        CampaignMapManager.i.ContinuePendingSiege();
    }
}