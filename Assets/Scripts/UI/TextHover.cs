using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

public class TextHover : MonoBehaviour
{
    [SerializeField] private GameObject hoverParent;
    [SerializeField] private TMP_Text tooltipText;
    [SerializeField] private Vector2 defaultOffset;
    [SerializeField, Min(0f)] private float screenEdgePadding = 8f;
    private readonly Vector3[] hoverCorners = new Vector3[4];

    void OnEnable()
    {
        TextHoverTrigger.onHoverEnter += ShowTooltip;
        TextHoverTrigger.onHoverExit += HideTooltip;
    }

    void OnDisable()
    {
        TextHoverTrigger.onHoverEnter -= ShowTooltip;
        TextHoverTrigger.onHoverExit -= HideTooltip;
    }

    public void ShowTooltip(string text)
    {
        hoverParent.SetActive(true);
        hoverParent.transform.SetAsLastSibling();
        tooltipText.text = text;
        AudioManager.Instance?.PlaySfx(AudioId.hover);
    }

    public void HideTooltip()
    {
        hoverParent.SetActive(false);
    }

    private void Update()
    {
        if (hoverParent == null || !hoverParent.activeSelf)
        {
            return;
        }

        Transform hoverTransform = hoverParent.transform;
        Transform siblingParent = hoverTransform.parent;
        if (siblingParent != null && hoverTransform.GetSiblingIndex() != siblingParent.childCount - 1)
        {
            hoverTransform.SetAsLastSibling();
        }

        if (Mouse.current == null)
        {
            return;
        }

        Vector2 pointerPosition = Mouse.current.position.ReadValue() + defaultOffset;
        RectTransform hoverRect = hoverParent.transform as RectTransform;
        RectTransform parentRect = hoverRect != null ? hoverRect.parent as RectTransform : null;
        Canvas canvas = hoverRect != null ? hoverRect.GetComponentInParent<Canvas>() : null;
        Camera uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.worldCamera
            : null;

        if (hoverRect == null || parentRect == null)
        {
            hoverParent.transform.position = pointerPosition;
            return;
        }

        if (!TrySetPositionAtScreenPoint(hoverRect, parentRect, pointerPosition, uiCamera))
        {
            return;
        }

        hoverRect.GetWorldCorners(hoverCorners);
        Vector2 firstCorner = RectTransformUtility.WorldToScreenPoint(uiCamera, hoverCorners[0]);
        Rect screenBounds = new Rect(firstCorner, Vector2.zero);
        for (int i = 1; i < hoverCorners.Length; i++)
        {
            Vector2 corner = RectTransformUtility.WorldToScreenPoint(uiCamera, hoverCorners[i]);
            screenBounds.xMin = Mathf.Min(screenBounds.xMin, corner.x);
            screenBounds.xMax = Mathf.Max(screenBounds.xMax, corner.x);
            screenBounds.yMin = Mathf.Min(screenBounds.yMin, corner.y);
            screenBounds.yMax = Mathf.Max(screenBounds.yMax, corner.y);
        }

        Vector2 screenCorrection = GetScreenCorrection(
            screenBounds,
            new Vector2(Screen.width, Screen.height),
            screenEdgePadding);
        if (screenCorrection != Vector2.zero)
        {
            TrySetPositionAtScreenPoint(
                hoverRect,
                parentRect,
                pointerPosition + screenCorrection,
                uiCamera);
        }
    }

    private static bool TrySetPositionAtScreenPoint(
        RectTransform hoverRect,
        RectTransform parentRect,
        Vector2 screenPoint,
        Camera uiCamera)
    {
        if (!RectTransformUtility.ScreenPointToWorldPointInRectangle(
                parentRect,
                screenPoint,
                uiCamera,
                out Vector3 worldPosition))
        {
            return false;
        }

        hoverRect.position = worldPosition;
        return true;
    }

    private static Vector2 GetScreenCorrection(Rect bounds, Vector2 screenSize, float padding)
    {
        float minX = Mathf.Max(0f, padding);
        float minY = Mathf.Max(0f, padding);
        float maxX = screenSize.x - minX;
        float maxY = screenSize.y - minY;
        Vector2 correction = Vector2.zero;

        correction.x = bounds.width > maxX - minX
            ? screenSize.x * 0.5f - bounds.center.x
            : Mathf.Clamp(0f, minX - bounds.xMin, maxX - bounds.xMax);
        correction.y = bounds.height > maxY - minY
            ? screenSize.y * 0.5f - bounds.center.y
            : Mathf.Clamp(0f, minY - bounds.yMin, maxY - bounds.yMax);

        return correction;
    }
}