using UnityEngine;

public class WorldspaceHealthbar : MonoBehaviour
{
    private const float baseFillWidth = 45f;
    [HideInInspector] public bool barPrompted = false;
    [SerializeField] GameObject graphicsParent;
    [SerializeField] RectTransform fillImage;
    private RectTransform healthbarTransform;
    private Camera cachedCamera;
    float verticalOffset = 35f; //the vertical offset of this bar off the fieldcharacter.

    private void Awake()
    {
        healthbarTransform = GetComponent<RectTransform>();
    }
    
    /// <summary>
    /// Called the first time damage is taken to make the bar visible (to reduce clutter on undamaged units)
    /// </summary>
    /// <param name="newPct"></param>
    public void PromptHealthbar()
    {
        graphicsParent.SetActive(true);
        barPrompted = true;
    }

    /// <summary>
    /// Called on unit death to remove a healthbar from the screen.
    /// </summary>
    public void CancelHealthbar()
    {
        barPrompted = false;
        graphicsParent.SetActive(false);
    }

    /// <summary>
    /// called in when damage is taken
    /// </summary>
    /// <param name="newPct"></param>
    public void UpdateBarFill(float newPct)
    {
        fillImage.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, baseFillWidth * Mathf.Clamp01(newPct));
    }

    public void SetFillColor(Color color)
    {
        if (fillImage == null) return;
        UnityEngine.UI.Image img = fillImage.GetComponent<UnityEngine.UI.Image>();
        if (img != null)
        {
            img.color = color;
        }
    }

    public void SetVerticalOffset(float offset)
    {
        verticalOffset = offset;
    }

    /// <summary>
    /// Takes the world position of an object and moves 
    /// </summary>
    /// <param name="worldposition"></param>
    public void UpdateBarPosition(Vector2 worldposition)
    {
        if (cachedCamera == null || !cachedCamera.isActiveAndEnabled)
        {
            cachedCamera = Camera.main;
        }

        if (cachedCamera == null || healthbarTransform == null)
        {
            return;
        }

        Vector3 screenPosition = cachedCamera.WorldToScreenPoint(worldposition);
        healthbarTransform.position = screenPosition + Vector3.up * verticalOffset;
    }
}