using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// A UI card that represents a group of soldiers. Stores a single integer, attached to a UI prefab. Integer is grabbed onclick to determine which group to select in the GroupUI script.
/// </summary>
public class GroupCard : MonoBehaviour
{
    public int groupNumber;
    [SerializeField] Button attachedButton;
    [SerializeField] Image unitIconImage;
    public event Action<int> onCardClicked;

    public void UpdateGroupIcon(Sprite icon)
    {
        if (unitIconImage == null)
        {
            unitIconImage = CreateOverlayIconImage();
        }

        if (unitIconImage != null)
        {
            unitIconImage.sprite = icon;
            unitIconImage.preserveAspect = true;
            unitIconImage.enabled = icon != null;
        }
    }

    private Image CreateOverlayIconImage()
    {
        Transform existing = transform.Find("UnitIcon");
        GameObject iconObj = existing != null ? existing.gameObject : new GameObject("UnitIcon", typeof(RectTransform));
        iconObj.transform.SetParent(transform, false);

        RectTransform rect = iconObj.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(4f, 4f);
        rect.offsetMax = new Vector2(-4f, -4f);

        Image img = iconObj.GetComponent<Image>();
        if (img == null) img = iconObj.AddComponent<Image>();
        img.raycastTarget = false;
        img.preserveAspect = true;
        return img;
    }
    void OnEnable()
    {
        attachedButton.onClick.AddListener(() => onCardClicked?.Invoke(groupNumber));
    }

    void OnDisable()
    {
        attachedButton.onClick.RemoveAllListeners(); //to prevent a memory leak
    }
}