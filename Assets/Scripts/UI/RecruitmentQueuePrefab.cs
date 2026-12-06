using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Component container for unit recruitment options within the CityPanel.
/// Left-click queues 1 unit; Right-click or Shift+Left-click queues the full remaining cap.
/// </summary>
public class RecruitmentQueuePrefab : MonoBehaviour, IPointerClickHandler
{
    public static event Action<UnitRecruitmentCapability> onUnitSelected;
    public static event Action<UnitRecruitmentCapability, int> onUnitQuantitySelected;

    [HideInInspector] public UnitRecruitmentCapability associatedCapability;
    [SerializeField] private Image portraitImage;
    [SerializeField] private TMP_Text titleText;
    [SerializeField] private TMP_Text detailsText;
    [SerializeField] private TMP_Text countBadgeText;
    private TextHoverTrigger hoverTrigger;

    public void BindRowUI(Image portrait, TMP_Text title, TMP_Text details)
    {
        portraitImage = portrait;
        titleText = title;
        detailsText = details;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (associatedCapability.UnitBase == null)
        {
            return;
        }

        int maxBatch = Mathf.Max(1, associatedCapability.RecruitmentCap);
        bool queueMax = eventData != null && (eventData.button == PointerEventData.InputButton.Right || IsShiftHeld());
        int quantity = queueMax ? maxBatch : 1;

        onUnitSelected?.Invoke(associatedCapability);
        onUnitQuantitySelected?.Invoke(associatedCapability, quantity);
    }

    public void setupOptionItem(UnitRecruitmentCapability capability)
    {
        associatedCapability = capability;
        if (capability.UnitBase == null) return;

        Image img = portraitImage != null ? portraitImage : GetComponent<Image>();
        if (img != null && capability.UnitBase.PortraitSprite != null)
        {
            img.sprite = capability.UnitBase.PortraitSprite;
        }

        int remainingCap = Mathf.Max(1, capability.RecruitmentCap);
        int unitCost = capability.UnitBase.RecruitmentCost;
        int recruitTime = capability.UnitBase.RecruitmentTime;

        if (titleText != null)
        {
            titleText.text = $"{capability.UnitBase.UnitName} (Cap: {remainingCap})";
        }

        if (detailsText != null)
        {
            detailsText.text = $"{unitCost}g  •  {recruitTime}t";
        }

        if (titleText == null)
        {
            EnsureBadgeText();
            if (countBadgeText != null)
            {
                countBadgeText.text = $"x{remainingCap}";
            }
        }

        hoverTrigger = GetComponent<TextHoverTrigger>();
        if (hoverTrigger != null)
        {
            hoverTrigger.UpdateTooltipText(
                $"{capability.UnitBase.UnitName} (Cap: {remainingCap})\n" +
                $"{capability.UnitBase.UnitDescription}\n" +
                $"Cost: {unitCost} per unit ({unitCost * remainingCap} for {remainingCap})\n" +
                $"Turns: {recruitTime}\n" +
                $"Left-click: Recruit 1 | Right-click / Shift+Click: Recruit {remainingCap}");
        }
    }

    private void EnsureBadgeText()
    {
        if (countBadgeText != null)
        {
            return;
        }

        Transform existing = transform.Find("CountBadge");
        if (existing != null)
        {
            countBadgeText = existing.GetComponent<TMP_Text>();
            if (countBadgeText != null) return;
        }

        countBadgeText = CreateCornerBadge(transform, "CountBadge");
    }

    private static bool IsShiftHeld()
    {
        return Keyboard.current != null && Keyboard.current.shiftKey.isPressed;
    }

    internal static TMP_Text CreateCornerBadge(Transform parent, string objectName)
    {
        GameObject badgeObj = new GameObject(objectName, typeof(RectTransform), typeof(TextMeshProUGUI));
        badgeObj.transform.SetParent(parent, false);

        RectTransform rt = badgeObj.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0f);
        rt.anchorMax = new Vector2(1f, 0.45f);
        rt.offsetMin = new Vector2(4f, 2f);
        rt.offsetMax = new Vector2(-4f, 0f);

        TextMeshProUGUI tmp = badgeObj.GetComponent<TextMeshProUGUI>();
        tmp.alignment = TextAlignmentOptions.BottomRight;
        tmp.fontSize = 18f;
        tmp.color = Color.white;
        tmp.raycastTarget = false;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        return tmp;
    }
}

/// <summary>
/// Interactive item for an active entry in a city's recruitment queue. Clicking cancels and refunds the batch.
/// </summary>
public class ActiveRecruitmentQueueItem : MonoBehaviour, IPointerClickHandler
{
    private int queueIndex;
    private Action<int> onCancelRequested;
    private TMP_Text badgeText;

    public void Initialize(int index, int batchSize, int turnsRemaining, Action<int> cancelCallback, bool showCornerBadge = true)
    {
        queueIndex = index;
        onCancelRequested = cancelCallback;

        if (!showCornerBadge)
        {
            return;
        }

        if (badgeText == null)
        {
            Transform existing = transform.Find("QueueBadge");
            badgeText = existing != null
                ? existing.GetComponent<TMP_Text>()
                : RecruitmentQueuePrefab.CreateCornerBadge(transform, "QueueBadge");
        }

        if (badgeText != null)
        {
            badgeText.text = $"x{batchSize} ({turnsRemaining}t)";
        }
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        onCancelRequested?.Invoke(queueIndex);
    }
}
