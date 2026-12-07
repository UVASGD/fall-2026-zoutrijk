using System.Collections.Generic;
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

    private readonly HashSet<Button> registeredButtons = new HashSet<Button>();

    void Start()
    {
        RegisterCampaignButtons();
    }

    void OnEnable()
    {
        endTurnButton.onClick.AddListener(OnEndTurn);
        RegisterCampaignButtons();
    }

    void OnDisable()
    {
        endTurnButton.onClick.RemoveListener(OnEndTurn);
        foreach (Button button in registeredButtons)
        {
            if (button != null)
            {
                button.onClick.RemoveListener(PlayButtonClickSfx);
            }
        }
        registeredButtons.Clear();
    }

    public void RegisterCampaignButtons()
    {
        Button[] buttons = GetComponentsInChildren<Button>(true);
        foreach (Button button in buttons)
        {
            if (button == null || registeredButtons.Contains(button))
            {
                continue;
            }

            button.onClick.AddListener(PlayButtonClickSfx);
            registeredButtons.Add(button);
        }
    }

    private void PlayButtonClickSfx()
    {
        AudioManager.Instance?.PlaySfx(AudioId.buttonClick);
    }

    /// <summary>
    /// updates the highlighted region UI. Content changes based on the current mapmode.
    /// </summary>
    /// <param name="region"></param>
    /// <param name="currentMode"></param>
    public void UpdateHighlightedRegionUI(Region region, Mapmode currentMode)
    {
        if (region == null)
        {
            contextualHighlightText.text = string.Empty;
            return;
        }

        if (currentMode == Mapmode.political)
        {
            string factionAdj = region.owner != null && region.owner.fBase != null ? $" ({region.owner.fBase.FactionAdjective})" : string.Empty;
            contextualHighlightText.text = $"{region.RegionName}{factionAdj}";
        }
        else if (currentMode == Mapmode.terrain)
        {
            string terrainName = region.RegionalTerrain != null ? region.RegionalTerrain.TerrainName : "Unknown";
            contextualHighlightText.text = $"{region.RegionName} : {terrainName}";
        }
    }

    /// <summary>
    /// Updates the context text prompt for the currently selected army.
    /// </summary>
    /// <param name="army"></param>
    public void UpdateHighlightedArmyUI(FieldArmy army)
    {
        if (contextualHighlightText == null)
        {
            return;
        }

        if (army == null)
        {
            contextualHighlightText.text = string.Empty;
            return;
        }

        string leaderName = army.General != null ? army.General.FullName : army.name;
        string regionName = army.currentRegion != null ? army.currentRegion.RegionName : "Unknown Region";
        string factionAdj = army.owner != null && army.owner.fBase != null ? $" ({army.owner.fBase.FactionAdjective})" : string.Empty;
        contextualHighlightText.text = $"{leaderName}'s Army in {regionName}{factionAdj}";
    }

    /// <summary>
    /// Update the contextual text prompt for the selected city.
    /// </summary>
    /// <param name="city"></param>
    public void UpdateHighlightedCityUI(MapCity city)
    {
        if (city == null)
        {
            contextualHighlightText.text = string.Empty;
            return;
        }

        string factionAdj = city.owner != null && city.owner.fBase != null ? $" ({city.owner.fBase.FactionAdjective})" : string.Empty;
        contextualHighlightText.text = $"{city.cityName}{factionAdj}";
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
        if (characterViewer != null)
        {
            characterViewer.OpenMenu(true);
            Sprite factionBanner = army != null && army.owner != null && army.owner.fBase != null
                ? army.owner.fBase.FactionBanner
                : null;
            characterViewer.ViewCharacter(army != null ? army.General : null, factionBanner);
        }
        ShowArmyContents(army);
    }

    public void RefreshGeneralDetailsIfOpen(FieldArmy army)
    {
        if (characterViewer == null || !characterViewer.IsOpen || army == null)
        {
            return;
        }

        Sprite factionBanner = army.owner != null && army.owner.fBase != null
            ? army.owner.fBase.FactionBanner
            : null;
        characterViewer.ViewCharacter(army.General, factionBanner);
    }

    public void RefreshCityPanelIfOpen()
    {
        if (cityPanel != null && cityPanel.IsOpen && cityPanel.CurrentCity != null)
        {
            cityPanel.RefreshPanelData(cityPanel.CurrentCity);
        }
    }

    /// <summary>
    /// Close the general details menu.
    /// </summary>
    public void HideGeneralDetails()
    {
        characterViewer.OpenMenu(false);
        HideArmyContents();
    }

    public void ShowArmyContents(FieldArmy army)
    {
        EnsureArmyContentsViewer();
        if (armyContentsViewer != null && army != null)
        {
            armyContentsViewer.OpenMenu(true);
            armyContentsViewer.ViewArmy(army);
        }
    }

    public void ShowGarrisonContents(MapCity city)
    {
        EnsureArmyContentsViewer();
        if (armyContentsViewer != null && city != null)
        {
            armyContentsViewer.OpenMenu(true);
            armyContentsViewer.ViewGarrison(city);
        }
    }

    public void HideArmyContents()
    {
        if (armyContentsViewer != null)
        {
            armyContentsViewer.OpenMenu(false);
        }
    }

    private void EnsureArmyContentsViewer()
    {
        if (armyContentsViewer != null)
        {
            return;
        }

        GameObject panelObj = new GameObject("ArmyContentsViewer", typeof(RectTransform), typeof(ArmyContentsViewer));
        panelObj.transform.SetParent(transform, false);

        RectTransform panelRt = panelObj.GetComponent<RectTransform>();
        panelRt.anchorMin = new Vector2(0.5f, 0f);
        panelRt.anchorMax = new Vector2(0.5f, 0f);
        panelRt.pivot = new Vector2(0.5f, 0f);
        panelRt.anchoredPosition = new Vector2(0f, 16f);
        panelRt.sizeDelta = new Vector2(520f, 130f);

        GameObject graphicsRoot = new GameObject("Graphics", typeof(RectTransform), typeof(Image));
        graphicsRoot.transform.SetParent(panelObj.transform, false);
        RectTransform graphicsRt = graphicsRoot.GetComponent<RectTransform>();
        graphicsRt.anchorMin = Vector2.zero;
        graphicsRt.anchorMax = Vector2.one;
        graphicsRt.offsetMin = Vector2.zero;
        graphicsRt.offsetMax = Vector2.zero;
        Image bg = graphicsRoot.GetComponent<Image>();
        bg.color = new Color(0.10f, 0.10f, 0.12f, 0.88f);

        GameObject headerObj = new GameObject("Header", typeof(RectTransform), typeof(TextMeshProUGUI));
        headerObj.transform.SetParent(graphicsRoot.transform, false);
        RectTransform headerRt = headerObj.GetComponent<RectTransform>();
        headerRt.anchorMin = new Vector2(0f, 1f);
        headerRt.anchorMax = new Vector2(1f, 1f);
        headerRt.pivot = new Vector2(0.5f, 1f);
        headerRt.anchoredPosition = new Vector2(0f, -6f);
        headerRt.sizeDelta = new Vector2(-20f, 26f);
        TMP_Text headerTmp = headerObj.GetComponent<TextMeshProUGUI>();
        headerTmp.fontSize = 18f;
        headerTmp.color = Color.white;
        headerTmp.alignment = TextAlignmentOptions.Left;
        headerTmp.raycastTarget = false;

        GameObject emptyObj = new GameObject("EmptyText", typeof(RectTransform), typeof(TextMeshProUGUI));
        emptyObj.transform.SetParent(graphicsRoot.transform, false);
        RectTransform emptyRt = emptyObj.GetComponent<RectTransform>();
        emptyRt.anchorMin = Vector2.zero;
        emptyRt.anchorMax = Vector2.one;
        emptyRt.offsetMin = new Vector2(12f, 10f);
        emptyRt.offsetMax = new Vector2(-12f, -34f);
        TMP_Text emptyTmp = emptyObj.GetComponent<TextMeshProUGUI>();
        emptyTmp.text = "No units stationed";
        emptyTmp.fontSize = 15f;
        emptyTmp.color = new Color(0.75f, 0.75f, 0.75f, 1f);
        emptyTmp.alignment = TextAlignmentOptions.Center;
        emptyTmp.raycastTarget = false;

        GameObject iconsObj = new GameObject("UnitIcons", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        iconsObj.transform.SetParent(graphicsRoot.transform, false);
        RectTransform iconsRt = iconsObj.GetComponent<RectTransform>();
        iconsRt.anchorMin = Vector2.zero;
        iconsRt.anchorMax = Vector2.one;
        iconsRt.offsetMin = new Vector2(12f, 10f);
        iconsRt.offsetMax = new Vector2(-12f, -34f);
        HorizontalLayoutGroup layout = iconsObj.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = 10f;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = false;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;

        armyContentsViewer = panelObj.GetComponent<ArmyContentsViewer>();
        armyContentsViewer.ConfigureRuntimeUI(graphicsRoot, headerTmp, emptyTmp, iconsObj.transform);
        armyContentsViewer.OpenMenu(false);
    }

    /// <summary>
    /// Takes an internal turncount from the campaignmanager and formats it as a year on the world's calendar.
    /// </summary>
    /// <param name="turnCount"></param>
    public void UpdateTurncountText(int turnCount)
    {
        if (yearText == null)
        {
            return;
        }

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
        if (moneyText != null)
        {
            moneyText.text = $"{newCurrency} ducats";
        }
    }

    /// <summary>
    /// Enables and places the worldspace highlight cursor on a highlighted object.
    /// </summary>
    /// <param name="target"></param>
    public void PlaceHighlightCursor(Transform target)
    {
        if (highlightCursor == null)
        {
            return;
        }
        highlightCursor.transform.SetParent(target, false);
        highlightCursor.transform.localPosition = Vector3.zero;
        highlightCursor.SetActive(true);
    }

    /// <summary>
    /// When an object is unselected, disable the highlight cursor.
    /// </summary>
    public void DisableHighlightCursor()
    {
        if (highlightCursor == null)
        {
            return;
        }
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
        if (show)
        {
            RegisterCampaignButtons();
            if (city != null)
            {
                ShowGarrisonContents(city);
            }
        }
        else if (armyContentsViewer != null && armyContentsViewer.CurrentCity != null)
        {
            armyContentsViewer.OpenMenu(false);
        }
    }

    public void ShowBattleDecision(FieldArmy attacker, FieldArmy defender, Region battleRegion = null, float extraAttackerManpower = 0f, float extraDefenderManpower = 0f)
    {
        if (previewScreen != null)
        {
            Region region = battleRegion != null ? battleRegion : (defender != null ? defender.currentRegion : null);
            previewScreen.PopulatePreviewScreen(attacker, defender, region, extraAttackerManpower, extraDefenderManpower);
            previewScreen.ToggleBattleUI(true);
        }
    }

    public void ShowSiegeDecision(FieldArmy playerArmy, MapCity targetCity, bool canRetreat = true, float extraAttackerManpower = 0f, float extraDefenderManpower = 0f)
    {
        if (previewScreen != null)
        {
            previewScreen.PopulateSiegePreviewScreen(playerArmy, targetCity, canRetreat, extraAttackerManpower, extraDefenderManpower);
            previewScreen.ToggleBattleUI(true);
        }
    }

    public void HideBattleDecision()
    {
        previewScreen?.ToggleBattleUI(false);
    }
}