using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Screen-space banner floating over a formation of units during battle.
/// Left-clicking a friendly banner selects its units; right-clicking an enemy banner orders a formation attack.
/// </summary>
public class FormationBanner : MonoBehaviour, IPointerClickHandler
{
    private RectTransform rectTransform;
    private Image backgroundImage;
    private Image fillBackgroundImage;
    private RectTransform fillRectTransform;
    private Image bannerIconImage;
    private TMP_Text labelText;
    private Camera cachedCamera;

    private bool isPlayerFormation;
    private readonly List<FieldCharacter> formationUnits = new List<FieldCharacter>();
    private Vector3 worldAnchor;

    private const float WaveringMoraleThreshold = 0.35f;
    private const float WaveringFlashSpeed = 6f;
    private static readonly Color WaveringDimColor = new Color(1f, 1f, 1f, 0.25f);

    public bool IsPlayerFormation => isPlayerFormation;
    public IReadOnlyList<FieldCharacter> FormationUnits => formationUnits;

    public static FormationBanner Create(Transform parent)
    {
        GameObject bannerObj = new GameObject("FormationBanner", typeof(RectTransform), typeof(Image), typeof(FormationBanner));
        bannerObj.transform.SetParent(parent, false);

        RectTransform rt = bannerObj.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(176f, 32f);

        Image bg = bannerObj.GetComponent<Image>();
        bg.color = new Color(0.08f, 0.08f, 0.10f, 0.65f);
        bg.raycastTarget = true;

        GameObject fillObj = new GameObject("BackgroundFill", typeof(RectTransform), typeof(Image));
        fillObj.transform.SetParent(bannerObj.transform, false);
        RectTransform fillRt = fillObj.GetComponent<RectTransform>();
        fillRt.anchorMin = Vector2.zero;
        fillRt.anchorMax = Vector2.one;
        fillRt.offsetMin = Vector2.zero;
        fillRt.offsetMax = Vector2.zero;
        Image fillImg = fillObj.GetComponent<Image>();
        fillImg.raycastTarget = false;

        GameObject iconObj = new GameObject("FactionBanner", typeof(RectTransform), typeof(Image));
        iconObj.transform.SetParent(bannerObj.transform, false);
        RectTransform iconRt = iconObj.GetComponent<RectTransform>();
        iconRt.anchorMin = new Vector2(0f, 0.5f);
        iconRt.anchorMax = new Vector2(0f, 0.5f);
        iconRt.pivot = new Vector2(0f, 0.5f);
        iconRt.anchoredPosition = new Vector2(4f, 0f);
        iconRt.sizeDelta = new Vector2(24f, 24f);
        Image iconImg = iconObj.GetComponent<Image>();
        iconImg.preserveAspect = true;
        iconImg.raycastTarget = false;
        iconObj.SetActive(false);

        GameObject textObj = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObj.transform.SetParent(bannerObj.transform, false);
        RectTransform textRt = textObj.GetComponent<RectTransform>();
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.offsetMin = new Vector2(30f, 2f);
        textRt.offsetMax = new Vector2(-4f, -2f);

        TextMeshProUGUI tmp = textObj.GetComponent<TextMeshProUGUI>();
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.fontSize = 14f;
        tmp.fontStyle = FontStyles.Bold;
        tmp.color = Color.white;
        tmp.raycastTarget = false;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;

        FormationBanner banner = bannerObj.GetComponent<FormationBanner>();
        banner.rectTransform = rt;
        banner.backgroundImage = bg;
        banner.fillBackgroundImage = fillImg;
        banner.fillRectTransform = fillRt;
        banner.bannerIconImage = iconImg;
        banner.labelText = tmp;
        return banner;
    }

    public void UpdateFormation(bool playerOwned, string title, List<FieldCharacter> units, Sprite factionBanner = null)
    {
        isPlayerFormation = playerOwned;
        formationUnits.Clear();

        Vector3 sum = Vector3.zero;
        int livingCount = 0;
        if (units != null)
        {
            foreach (FieldCharacter u in units)
            {
                if (u != null && !u.IsDead && u.gameObject.activeInHierarchy)
                {
                    formationUnits.Add(u);
                    sum += u.transform.position;
                    livingCount++;
                }
            }
        }

        if (livingCount == 0)
        {
            gameObject.SetActive(false);
            return;
        }

        gameObject.SetActive(true);
        worldAnchor = (sum / livingCount) + new Vector3(0f, 1.25f, 0f);

        if (backgroundImage != null)
        {
            backgroundImage.color = new Color(0.08f, 0.08f, 0.10f, 0.65f);
        }

        if (fillBackgroundImage != null)
        {
            fillBackgroundImage.color = playerOwned
                ? new Color(0.14f, 0.36f, 0.72f, 0.88f)
                : new Color(0.68f, 0.14f, 0.14f, 0.88f);
        }

        RefreshFatigueFill();

        if (bannerIconImage != null)
        {
            bannerIconImage.sprite = factionBanner;
            bannerIconImage.gameObject.SetActive(factionBanner != null);
        }

        if (labelText != null)
        {
            labelText.text = $"{title} ({livingCount})";
        }

        RefreshLabelFlash(Time.unscaledTime);
        UpdateScreenPosition();
    }

    private void Update()
    {
        if (gameObject.activeSelf)
        {
            RefreshLabelFlash(Time.unscaledTime);
        }
    }

    public bool IsWaveringNearBreaking()
    {
        float sumMoraleRatio = 0f;
        int livingCount = 0;
        bool hasNonShattered = false;

        foreach (FieldCharacter u in formationUnits)
        {
            if (u == null || u.IsDead)
            {
                continue;
            }

            float ratio = u.MaxMorale > 0f ? Mathf.Clamp01(u.CurrentMorale / u.MaxMorale) : 1f;
            sumMoraleRatio += ratio;
            livingCount++;
            if (!u.IsShattered)
            {
                hasNonShattered = true;
            }
        }

        if (livingCount == 0 || !hasNonShattered)
        {
            return false;
        }

        float avgMoraleRatio = sumMoraleRatio / livingCount;
        return avgMoraleRatio <= WaveringMoraleThreshold;
    }

    public void RefreshLabelFlash(float unscaledTime)
    {
        if (labelText == null)
        {
            return;
        }

        if (!IsWaveringNearBreaking())
        {
            labelText.color = Color.white;
            return;
        }

        float pulse = Mathf.PingPong(unscaledTime * WaveringFlashSpeed, 1f);
        labelText.color = Color.Lerp(WaveringDimColor, Color.white, pulse);
    }

    public void RefreshFatigueFill()
    {
        if (fillRectTransform == null)
        {
            return;
        }

        float sumRatio = 0f;
        int livingCount = 0;
        foreach (FieldCharacter u in formationUnits)
        {
            if (u != null && !u.IsDead)
            {
                sumRatio += u.FatigueRatio;
                livingCount++;
            }
        }

        float avgRatio = livingCount > 0 ? Mathf.Clamp01(sumRatio / livingCount) : 0f;
        fillRectTransform.anchorMin = Vector2.zero;
        fillRectTransform.anchorMax = new Vector2(avgRatio, 1f);
        fillRectTransform.offsetMin = Vector2.zero;
        fillRectTransform.offsetMax = Vector2.zero;
    }

    public void UpdateScreenPosition()
    {
        if (!gameObject.activeSelf || rectTransform == null)
        {
            return;
        }

        RefreshFatigueFill();

        if (cachedCamera == null || !cachedCamera.isActiveAndEnabled)
        {
            cachedCamera = Camera.main;
        }

        if (cachedCamera == null)
        {
            return;
        }

        Vector3 screenPos = cachedCamera.WorldToScreenPoint(worldAnchor);
        if (screenPos.z < 0f)
        {
            return;
        }

        rectTransform.position = screenPos;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (BattleManager.i != null && BattleManager.i.battleState == BattleState.Deployment)
        {
            return;
        }

        if (formationUnits.Count == 0 || MouseController.i == null)
        {
            return;
        }

        PointerEventData.InputButton button = eventData != null
            ? eventData.button
            : (isPlayerFormation ? PointerEventData.InputButton.Left : PointerEventData.InputButton.Right);

        if (isPlayerFormation && button == PointerEventData.InputButton.Left)
        {
            MouseController.i.SelectUnits(formationUnits);
            AudioManager.Instance?.PlaySfx(AudioId.buttonClick);
        }
        else if (!isPlayerFormation && button == PointerEventData.InputButton.Right)
        {
            if (MouseController.i.IssueFormationAttackOrder(formationUnits))
            {
                AudioManager.Instance?.PlaySfx(AudioId.commandSound);
            }
            else
            {
                AudioManager.Instance?.PlaySfx(AudioId.clickError);
            }
        }
    }
}

/// <summary>
/// Spawns and updates FormationBanners for player groups/army and enemy formations during battle.
/// </summary>
public class FormationBannerManager : MonoBehaviour
{
    private readonly List<FormationBanner> activeBanners = new List<FormationBanner>();
    private float refreshTimer;
    private const float RefreshInterval = 0.15f;
    private Sprite playerBannerSprite;
    private Sprite enemyBannerSprite;
    private bool resolvedBanners;

    private readonly Dictionary<UnitBase, List<FieldCharacter>> playerUnitGroupsScratch = new Dictionary<UnitBase, List<FieldCharacter>>();
    private readonly Dictionary<UnitBase, List<FieldCharacter>> enemyUnitGroupsScratch = new Dictionary<UnitBase, List<FieldCharacter>>();
    private readonly List<FieldCharacter> playerFallbackScratch = new List<FieldCharacter>();
    private readonly List<FieldCharacter> enemyFallbackScratch = new List<FieldCharacter>();
    private readonly HashSet<FieldCharacter> groupedPlayersScratch = new HashSet<FieldCharacter>();

    private void LateUpdate()
    {
        if (BattleManager.i != null && BattleManager.i.battleState == BattleState.BattleEnded)
        {
            SetAllBannersActive(false);
            return;
        }

        refreshTimer -= Time.unscaledDeltaTime;
        if (refreshTimer <= 0f)
        {
            refreshTimer = RefreshInterval;
            RefreshBanners();
        }
        else
        {
            foreach (FormationBanner banner in activeBanners)
            {
                if (banner != null && banner.gameObject.activeSelf)
                {
                    banner.UpdateScreenPosition();
                }
            }
        }
    }

    private void RefreshBanners()
    {
        if (!resolvedBanners)
        {
            resolvedBanners = true;
            BattleMapMessenger messenger = FindAnyObjectByType<BattleMapMessenger>();
            if (messenger != null && messenger.battleContext != null)
            {
                playerBannerSprite = messenger.battleContext.playerFactionBanner;
                enemyBannerSprite = messenger.battleContext.enemyFactionBanner;
            }
        }

        ClearGroupBuckets(playerUnitGroupsScratch);
        ClearGroupBuckets(enemyUnitGroupsScratch);
        playerFallbackScratch.Clear();
        enemyFallbackScratch.Clear();
        groupedPlayersScratch.Clear();

        int bannerIndex = 0;

        if (GroupUI.i != null && GroupUI.i.SoldierGroups != null)
        {
            IReadOnlyList<SoldierGroup> groups = GroupUI.i.SoldierGroups;
            for (int i = 0; i < groups.Count; i++)
            {
                SoldierGroup group = groups[i];
                if (group == null || group.AssignedSoldiers == null || group.AssignedSoldiers.Count == 0)
                {
                    continue;
                }

                foreach (FieldCharacter soldier in group.AssignedSoldiers)
                {
                    if (soldier != null && !soldier.IsDead)
                    {
                        groupedPlayersScratch.Add(soldier);
                    }
                }

                UnitBase prevalent = group.GetMostPrevalentUnitBase();
                string groupTitle = prevalent != null ? prevalent.UnitName : $"Group {i + 1}";
                GetOrCreateBanner(bannerIndex++).UpdateFormation(true, groupTitle, group.AssignedSoldiers, playerBannerSprite);
            }
        }

        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null || character.IsDead || !character.gameObject.activeInHierarchy)
            {
                continue;
            }

            UnitBase unitBase = character.Unit != null ? character.Unit._base : null;
            if (character.PlayerControlled)
            {
                if (groupedPlayersScratch.Contains(character))
                {
                    continue;
                }

                AddToGroupBucket(playerUnitGroupsScratch, playerFallbackScratch, unitBase, character);
            }
            else
            {
                AddToGroupBucket(enemyUnitGroupsScratch, enemyFallbackScratch, unitBase, character);
            }
        }

        foreach (KeyValuePair<UnitBase, List<FieldCharacter>> entry in playerUnitGroupsScratch)
        {
            if (entry.Value.Count > 0)
            {
                GetOrCreateBanner(bannerIndex++).UpdateFormation(true, entry.Key.UnitName, entry.Value, playerBannerSprite);
            }
        }

        if (playerFallbackScratch.Count > 0)
        {
            GetOrCreateBanner(bannerIndex++).UpdateFormation(true, "Army", playerFallbackScratch, playerBannerSprite);
        }

        foreach (KeyValuePair<UnitBase, List<FieldCharacter>> entry in enemyUnitGroupsScratch)
        {
            if (entry.Value.Count > 0)
            {
                GetOrCreateBanner(bannerIndex++).UpdateFormation(false, entry.Key.UnitName, entry.Value, enemyBannerSprite);
            }
        }

        if (enemyFallbackScratch.Count > 0)
        {
            GetOrCreateBanner(bannerIndex++).UpdateFormation(false, "Enemy", enemyFallbackScratch, enemyBannerSprite);
        }

        for (int i = bannerIndex; i < activeBanners.Count; i++)
        {
            if (activeBanners[i] != null)
            {
                activeBanners[i].gameObject.SetActive(false);
            }
        }
    }

    private static void ClearGroupBuckets(Dictionary<UnitBase, List<FieldCharacter>> buckets)
    {
        foreach (List<FieldCharacter> list in buckets.Values)
        {
            list.Clear();
        }
    }

    public struct UnitGroupSnapshot
    {
        public string GroupKey;
        public string Title;
        public bool IsPlayerGroup;
        public List<FieldCharacter> Units;
    }

    /// <summary>
    /// Collects the active battle unit groups matching the overhead formation banners
    /// (player SoldierGroups first, then ungrouped player and enemy units bucketed by UnitBase).
    /// </summary>
    public static void CollectUnitGroups(List<UnitGroupSnapshot> results, FieldCharacter excludedUnit = null)
    {
        if (results == null)
        {
            return;
        }

        results.Clear();
        HashSet<FieldCharacter> groupedPlayers = new HashSet<FieldCharacter>();

        if (GroupUI.i != null && GroupUI.i.SoldierGroups != null)
        {
            IReadOnlyList<SoldierGroup> groups = GroupUI.i.SoldierGroups;
            for (int i = 0; i < groups.Count; i++)
            {
                SoldierGroup group = groups[i];
                if (group == null || group.AssignedSoldiers == null || group.AssignedSoldiers.Count == 0)
                {
                    continue;
                }

                List<FieldCharacter> living = new List<FieldCharacter>();
                foreach (FieldCharacter soldier in group.AssignedSoldiers)
                {
                    if (soldier != null && soldier != excludedUnit && !soldier.IsDead && soldier.Unit != null)
                    {
                        living.Add(soldier);
                        groupedPlayers.Add(soldier);
                    }
                }

                if (living.Count > 0)
                {
                    UnitBase prevalent = group.GetMostPrevalentUnitBase();
                    string title = prevalent != null ? prevalent.UnitName : $"Group {i + 1}";
                    results.Add(new UnitGroupSnapshot
                    {
                        GroupKey = $"SG_{group.GetHashCode()}",
                        Title = title,
                        IsPlayerGroup = true,
                        Units = living
                    });
                }
            }
        }

        Dictionary<UnitBase, List<FieldCharacter>> playerBuckets = new Dictionary<UnitBase, List<FieldCharacter>>();
        Dictionary<UnitBase, List<FieldCharacter>> enemyBuckets = new Dictionary<UnitBase, List<FieldCharacter>>();
        List<FieldCharacter> playerFallback = new List<FieldCharacter>();
        List<FieldCharacter> enemyFallback = new List<FieldCharacter>();

        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null || character == excludedUnit || character.IsDead || character.Unit == null)
            {
                continue;
            }

            UnitBase unitBase = character.Unit._base;
            if (character.PlayerControlled)
            {
                if (!groupedPlayers.Contains(character))
                {
                    AddToGroupBucket(playerBuckets, playerFallback, unitBase, character);
                }
            }
            else
            {
                AddToGroupBucket(enemyBuckets, enemyFallback, unitBase, character);
            }
        }

        foreach (KeyValuePair<UnitBase, List<FieldCharacter>> entry in playerBuckets)
        {
            if (entry.Value.Count > 0)
            {
                results.Add(new UnitGroupSnapshot
                {
                    GroupKey = $"P_{entry.Key.GetEntityId()}",
                    Title = entry.Key.UnitName,
                    IsPlayerGroup = true,
                    Units = entry.Value
                });
            }
        }

        if (playerFallback.Count > 0)
        {
            results.Add(new UnitGroupSnapshot
            {
                GroupKey = "P_Fallback",
                Title = "Army",
                IsPlayerGroup = true,
                Units = playerFallback
            });
        }

        foreach (KeyValuePair<UnitBase, List<FieldCharacter>> entry in enemyBuckets)
        {
            if (entry.Value.Count > 0)
            {
                results.Add(new UnitGroupSnapshot
                {
                    GroupKey = $"E_{entry.Key.GetEntityId()}",
                    Title = entry.Key.UnitName,
                    IsPlayerGroup = false,
                    Units = entry.Value
                });
            }
        }

        if (enemyFallback.Count > 0)
        {
            results.Add(new UnitGroupSnapshot
            {
                GroupKey = "E_Fallback",
                Title = "Enemy",
                IsPlayerGroup = false,
                Units = enemyFallback
            });
        }
    }

    private static void AddToGroupBucket(
        Dictionary<UnitBase, List<FieldCharacter>> buckets,
        List<FieldCharacter> fallback,
        UnitBase unitBase,
        FieldCharacter unit)
    {
        if (unitBase == null)
        {
            fallback.Add(unit);
            return;
        }

        if (!buckets.TryGetValue(unitBase, out List<FieldCharacter> list))
        {
            list = new List<FieldCharacter>();
            buckets[unitBase] = list;
        }
        list.Add(unit);
    }

    private FormationBanner GetOrCreateBanner(int index)
    {
        while (activeBanners.Count <= index)
        {
            activeBanners.Add(FormationBanner.Create(transform));
        }

        return activeBanners[index];
    }

    private void SetAllBannersActive(bool active)
    {
        foreach (FormationBanner banner in activeBanners)
        {
            if (banner != null)
            {
                banner.gameObject.SetActive(active);
            }
        }
    }
}
