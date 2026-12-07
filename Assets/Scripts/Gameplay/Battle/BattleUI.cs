using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// The central handler for on-screen battle UI elements. Some are encapsulated into their own scripts (such as the GroupUI).
/// Currently some mechanical functionality is handled here, which calls for refactor later.
/// </summary>
public class BattleUI : MonoBehaviour
{
    public static BattleUI i;
    public List<FieldCharacter> highlightedUnits = new List<FieldCharacter>();
    private Vector2 selectorOrigin;
    private bool isSelecting;

    [SerializeField] private Image selectorBox;
    [SerializeField] private GroupUI groupUI;
    [SerializeField] private Material movementPathMaterial;
    [SerializeField] private Color movementPathColor = new Color(0.2f, 0.85f, 1f, 1f);
    [SerializeField] private float movementPathWidth = 0.12f;
    [SerializeField] private int movementPathSortingOrder = 10; 
    [SerializeField] TMP_Text prisonerCount;
    [Header("Post-Battle Results UI")]
    [SerializeField] private GameObject battleResultsPanel;
    [SerializeField] private TMP_Text battleResultsTitleText;
    [SerializeField] private TMP_Text battleResultsSummaryText;
    [SerializeField] private Button returnToCampaignButton;
    [Header("Prisoner Disposition Menu")]
    [SerializeField] private GameObject prisonerDispositionMenu;
    [SerializeField] private TMP_Text prisonerDispositionStatusText;
    [SerializeField] private Button ransomPrisonersButton;
    [SerializeField] private Button releasePrisonersButton;
    [SerializeField] private Button executePrisonersButton;
    [Header("Surrender UI")]
    [SerializeField] private Button surrenderButton;
    [SerializeField] private Sprite surrenderIconSprite;
    private readonly List<LineRenderer> activeMovementLines = new List<LineRenderer>();

    public List<FieldCharacter> HighlightedUnits => highlightedUnits;
    public Vector2 SelectorOrigin => selectorOrigin;

    void Awake()
    {
        if (i == null)
        {
            i = this;
        }
    }

    void Start()
    {
        EnsureSurrenderButton();
    }

    private void EnsureSurrenderButton()
    {
        if (surrenderButton == null)
        {
            Transform speedParent = transform.Find("SpeedButtonParent");
            Transform parentTransform = speedParent != null ? speedParent.parent : transform;

            GameObject btnObj = new GameObject("SurrenderButton", typeof(RectTransform), typeof(Image), typeof(Button));
            btnObj.transform.SetParent(parentTransform, false);

            RectTransform rt = btnObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-265f, -16f);
            rt.sizeDelta = new Vector2(68f, 68f);

            Image bg = btnObj.GetComponent<Image>();
            bg.color = new Color(0.18f, 0.14f, 0.14f, 0.9f);

            if (surrenderIconSprite != null)
            {
                GameObject iconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconObj.transform.SetParent(btnObj.transform, false);
                RectTransform iconRt = iconObj.GetComponent<RectTransform>();
                iconRt.anchorMin = Vector2.zero;
                iconRt.anchorMax = Vector2.one;
                iconRt.offsetMin = new Vector2(8f, 8f);
                iconRt.offsetMax = new Vector2(-8f, -8f);
                Image iconImg = iconObj.GetComponent<Image>();
                iconImg.sprite = surrenderIconSprite;
                iconImg.preserveAspect = true;
                iconImg.raycastTarget = false;
            }

            surrenderButton = btnObj.GetComponent<Button>();
            TextHoverTrigger hover = btnObj.AddComponent<TextHoverTrigger>();
            hover.tooltipText = "Full Surrender\nPay ransom to retreat back to the campaign map";
        }

        if (surrenderButton != null)
        {
            surrenderButton.onClick.RemoveListener(OnSurrenderClicked);
            surrenderButton.onClick.AddListener(OnSurrenderClicked);
        }
    }

    private void OnSurrenderClicked()
    {
        BattleManager.i?.SurrenderBattle();
    }

    public void SetSelecting(bool selecting)
    {
        isSelecting = selecting;

        if (selectorBox == null)
        {
            return;
        }

        selectorBox.gameObject.SetActive(selecting);

        if (selecting)
        {
            PlaceSelectorOrigin(MouseController.i.CurrentMousePos);
        }
    }

    public void SetHighlightedUnits(List<FieldCharacter> units)
    {
        highlightedUnits.Clear();

        if (units == null)
        {
            return;
        }

        highlightedUnits.AddRange(units.Where(unit => unit != null));
    }

    public void ClearHighlightedUnits()
    {
        highlightedUnits.Clear();
    }

    public void PlaceSelectorOrigin(Vector2 origin)
    {
        selectorOrigin = origin;
        UpdateSelectorCorner();
    }

    public void UpdateSelectorCorner()
    {
        if (selectorBox == null)
        {
            return;
        }

        Vector2 currentPosition = MouseController.i != null ? MouseController.i.CurrentMousePos : selectorOrigin;
        Vector2 bottomLeft = new Vector2(Mathf.Min(selectorOrigin.x, currentPosition.x), Mathf.Min(selectorOrigin.y, currentPosition.y));
        Vector2 topRight = new Vector2(Mathf.Max(selectorOrigin.x, currentPosition.x), Mathf.Max(selectorOrigin.y, currentPosition.y));

        RectTransform boxRect = selectorBox.rectTransform;
        RectTransform parentRect = boxRect.parent as RectTransform;
        if (parentRect != null)
        {
            Canvas canvas = selectorBox.canvas;
            Camera uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, bottomLeft, uiCamera, out Vector2 localBottomLeft) &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, topRight, uiCamera, out Vector2 localTopRight))
            {
                Vector2 size = localTopRight - localBottomLeft;
                Vector2 pivotOffset = new Vector2(size.x * boxRect.pivot.x, size.y * boxRect.pivot.y);
                boxRect.localPosition = localBottomLeft + pivotOffset;
                boxRect.sizeDelta = size;
                return;
            }
        }

        boxRect.position = bottomLeft;
        boxRect.sizeDelta = topRight - bottomLeft;
    }

    void Update()
    {
        if (isSelecting)
        {
            UpdateSelectorCorner();
        }

        OverlayTile.UpdateAllWallHealthbars();
    }

    public void AttemptGrouping()
    {
        if (highlightedUnits.Count > 0)
        {
            groupUI.AddGroup(new SoldierGroup(highlightedUnits));
            highlightedUnits.Clear();
            groupUI.UpdateNumberOfSelectedUnits(0, true);

            Debug.Log("Attempting to group selected units.");
        }
    }

    public void UpdatePrisonerCount(int newCount)
    {
        prisonerCount.text = $"{newCount} prisoners captured";
    }

    public void ShowBattleResults(BattleOutcomeData outcome)
    {
        if (outcome == null || battleResultsPanel == null)
        {
            return;
        }

        if (surrenderButton != null)
        {
            surrenderButton.gameObject.SetActive(false);
        }

        if (battleResultsTitleText != null)
        {
            battleResultsTitleText.text = outcome.playerSurrendered
                ? "Surrendered"
                : (outcome.playerVictory ? "Victory!" : "Defeat");
        }

        if (battleResultsSummaryText != null)
        {
            string summaryHeader = outcome.battleSummary != null
                ? $"{outcome.battleSummary.FormatBriefSummary(true)}\n"
                : string.Empty;
            string ransomLine = outcome.playerSurrendered
                ? $"Ransom paid: {outcome.surrenderRansomCost} gold\n"
                : string.Empty;
            battleResultsSummaryText.text =
                summaryHeader +
                ransomLine +
                $"Enemy casualties: {outcome.enemyCasualties}\n" +
                $"Friendly casualties: {outcome.playerCasualties}\n" +
                $"Prisoners captured: {outcome.prisonersCaptured}";
        }

        ConfigurePrisonerDispositionMenu(outcome);

        if (returnToCampaignButton != null)
        {
            returnToCampaignButton.onClick.RemoveAllListeners();
            returnToCampaignButton.onClick.AddListener(() => BattleManager.i?.ReturnToCampaign());
        }

        battleResultsPanel.SetActive(true);
        AudioManager.Instance?.PlaySfx(outcome.playerVictory ? AudioId.battleWon : AudioId.battleLost);
    }

    private void ConfigurePrisonerDispositionMenu(BattleOutcomeData outcome)
    {
        if (prisonerDispositionMenu == null)
        {
            return;
        }

        bool hasPrisonersToResolve = outcome != null && outcome.playerVictory && outcome.prisonersCaptured > 0;
        prisonerDispositionMenu.SetActive(hasPrisonersToResolve);
        if (!hasPrisonersToResolve)
        {
            return;
        }

        BindPrisonerButton(ransomPrisonersButton, outcome, PrisonerDisposition.Ransom);
        BindPrisonerButton(releasePrisonersButton, outcome, PrisonerDisposition.Release);
        BindPrisonerButton(executePrisonersButton, outcome, PrisonerDisposition.Execute);
        SelectPrisonerDisposition(outcome, outcome.prisonerDisposition);
    }

    private void BindPrisonerButton(Button button, BattleOutcomeData outcome, PrisonerDisposition disposition)
    {
        if (button == null)
        {
            return;
        }

        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(() => SelectPrisonerDisposition(outcome, disposition));
    }

    private void SelectPrisonerDisposition(BattleOutcomeData outcome, PrisonerDisposition disposition)
    {
        if (outcome == null)
        {
            return;
        }

        outcome.prisonerDisposition = disposition;

        if (ransomPrisonersButton != null) ransomPrisonersButton.interactable = disposition != PrisonerDisposition.Ransom;
        if (releasePrisonersButton != null) releasePrisonersButton.interactable = disposition != PrisonerDisposition.Release;
        if (executePrisonersButton != null) executePrisonersButton.interactable = disposition != PrisonerDisposition.Execute;

        if (prisonerDispositionStatusText != null)
        {
            const int prisonerRansomValue = 25;
            prisonerDispositionStatusText.text = disposition switch
            {
                PrisonerDisposition.Ransom => $"Ransom {outcome.prisonersCaptured} prisoners (+{outcome.prisonersCaptured * prisonerRansomValue} gold, +Respect)",
                PrisonerDisposition.Release => $"Release {outcome.prisonersCaptured} prisoners (++Respect)",
                PrisonerDisposition.Execute => $"Execute {outcome.prisonersCaptured} prisoners (--Respect)",
                _ => string.Empty
            };
        }
    }
}