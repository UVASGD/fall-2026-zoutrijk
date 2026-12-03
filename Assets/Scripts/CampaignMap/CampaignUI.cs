using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Stores behaviors pertaining to campaign UI. Exists as a means to prevent the CampaignMapManager from becoming ridiculously large in the future (encapsulation)
/// </summary>
public class CampaignUI : MonoBehaviour
{
    #region UI elements
    [SerializeField] TMP_Text contextualHighlightText;
    [SerializeField] RegionDetailsMenu regionDetails;
    [SerializeField] CharacterViewer characterViewer;
    [SerializeField] ArmyContentsViewer armyContentsViewer;
    [SerializeField] TMP_Text yearText;
    [SerializeField] int startingYear;
    [SerializeField] TMP_Text moneyText; //displays the player's current currency
    [SerializeField] GameObject highlightCursor; //a cursor gameobject that points at the current city/fieldarmy
    [SerializeField] Button endTurnButton;
    [SerializeField] CityPanel cityPanel;
    [SerializeField] BattlePreviewScreen previewScreen;
    #endregion

    void OnEnable()
    {
        endTurnButton.onClick.AddListener(OnEndTurn);
    }

    void OnDisable()
    {
        endTurnButton.onClick.RemoveAllListeners();
    }

    /// <summary>
    /// updates the highlighted region UI. Content changes based on the current mapmode.
    /// </summary>
    /// <param name="region"></param>
    /// <param name="currentMode"></param>
    public void UpdateHighlightedRegionUI(Region region, Mapmode currentMode)
    {
        if (currentMode == Mapmode.political)
            contextualHighlightText.text = region != null ? $"{region.RegionName} ({region.owner.fBase.FactionAdjective})" : string.Empty;
        else if (currentMode == Mapmode.terrain)
            contextualHighlightText.text = region != null ? $"{region.RegionName} : {region.RegionalTerrain.TerrainName}" : string.Empty;
    }

    /// <summary>
    /// Updates the context text prompt for the currently selected army.
    /// </summary>
    /// <param name="army"></param>
    public void UpdateHighlightedArmyUI(FieldArmy army)
    {
        contextualHighlightText.text = army != null ? $"{army.General.FullName}'s Army in {army.currentRegion.RegionName} ({army.owner.fBase.FactionAdjective})" : string.Empty;
    }

    /// <summary>
    /// Update the contextual text prompt for the selected city.
    /// </summary>
    /// <param name="city"></param>
    public void UpdateHighlightedCityUI(MapCity city)
    {
        contextualHighlightText.text = city != null ? $"{city.cityName} ({city.owner.fBase.FactionAdjective})" : string.Empty;
    }

    /// <summary>
    /// Exposes regional details using the generic object details menu.
    /// </summary>
    /// <param name="region"></param>
    public void ShowRegionDetails(Region region)
    {
        regionDetails.EnableDetailsGraphics(true);

        regionDetails.ShowRegionDetails(region.RegionName, region.LocalNoble.NobleName, region.currentPopulation, region.RegionalBanner);
    }

    /// <summary>
    /// Disables regional details in the UI
    /// </summary>
    public void HideRegionDetails()
    {
        regionDetails.EnableDetailsGraphics(false);
    }

    /// <summary>
    /// Displays a general's details in the character viewer UI. This includes their portrait, name, and traits.
    /// </summary>
    /// <param name="army"></param>
    public void ShowGeneralDetails(FieldArmy army)
    {
        characterViewer.OpenMenu(true);
        characterViewer.ViewCharacter(army.General);
        if (armyContentsViewer != null)
        {
            armyContentsViewer.OpenMenu(true);
            armyContentsViewer.ViewArmy(army);
        }
    }

    /// <summary>
    /// Close the general details menu.
    /// </summary>
    public void HideGeneralDetails()
    {
        characterViewer.OpenMenu(false);
        if (armyContentsViewer != null)
        {
            armyContentsViewer.OpenMenu(false);
        }
    }

    /// <summary>
    /// Takes an internal turncount from the campaignmanager and formats it as a year on the world's calendar.
    /// </summary>
    /// <param name="turnCount"></param>
    public void UpdateTurncountText(int turnCount)
    {
        //check if even or odd. Even is Summer, Odd is winter.
        if (turnCount % 2 == 0)
        {
            yearText.text = $"Summer, {(turnCount / 2) + startingYear} P.A.";
        }
        else
        {
            yearText.text = $"Winter, {turnCount / 2 + startingYear} P.A.";
        }

    }

    /// <summary>
    /// Call whenever player currency changes for whatever reason, particularly on campaign start and at the beginning of each turn
    /// </summary>
    /// <param name="newCurrency"></param>
    public void UpdateCurrencyText(int newCurrency)
    {
        moneyText.text = $"{newCurrency} ducats";
    }

    /// <summary>
    /// Enables and places the worldspace highlight cursor on a highlighted object.
    /// </summary>
    /// <param name="target"></param>
    public void PlaceHighlightCursor(Transform target)
    {
        highlightCursor.transform.SetParent(target, false);
        highlightCursor.transform.localPosition = Vector3.zero;
        highlightCursor.SetActive(true);
    }

    /// <summary>
    /// When an object is unselected, disable the highlight cursor.
    /// </summary>
    public void DisableHighlightCursor()
    {
        highlightCursor.transform.SetParent(null, true);
        highlightCursor.SetActive(false);
    }

    /// <summary>
    /// Tells the campaignMapManager to begin the end turn.
    /// </summary>
    public void OnEndTurn()
    {
        CampaignMapManager.i.OnEndTurn();
    }

    /// <summary>
    /// Refresh of the UI whenever a new turn is started.
    /// </summary>
    public void OnTurnStart()
    {
        UpdateTurncountText(CampaignMapManager.i.IncrementTurnCounter());
    }

    /// <summary>
    /// Shows or hides the city panel UI
    /// </summary>
    /// <param name="show"></param>
    /// <param name="city"></param>
    public MapCity ActiveCityPanelCity => cityPanel != null && cityPanel.IsOpen ? cityPanel.CurrentCity : null;

    public void ShowCityPanel(bool show, MapCity city = null) //default null value in case you just want to hide it 
    {
        if (city != null) cityPanel.RefreshPanelData(city);
        cityPanel.ShowCityPanel(show);
    }

    public void ShowBattleDecision(FieldArmy playerArmy, FieldArmy enemyArmy)
    {
        if (previewScreen != null)
        {
            previewScreen.PopulatePreviewScreen(playerArmy, enemyArmy, enemyArmy.currentRegion);
            previewScreen.ToggleBattleUI(true);
        }
    }

    public void ShowSiegeDecision(FieldArmy playerArmy, MapCity targetCity)
    {
        if (previewScreen != null)
        {
            previewScreen.PopulateSiegePreviewScreen(playerArmy, targetCity);
            previewScreen.ToggleBattleUI(true);
        }
    }

    public void HideBattleDecision()
    {
        previewScreen?.ToggleBattleUI(false);
    }
}