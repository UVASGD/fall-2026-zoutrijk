using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The graphical frontend of a combat unit.
/// </summary>
public partial class FieldCharacter : MonoBehaviour, ObjectHP
{
    public static event Action<FieldCharacter> onFieldCharacterDied;

    #region Fields
    [SerializeField] bool isGeneral; //whether or not the fieldCharacter is a general
    public bool IsGeneral => isGeneral;
    [SerializeField] General generalName; //used if the general dies in battle
    public General AttachedGeneral => generalName;
    [SerializeField, Min(1)] int generalAuraRadius = 10;
    public int GeneralAuraRadius => Mathf.Max(1, generalAuraRadius);
    [SerializeField] GameObject healthbarPrefab;
    private static GameObject sharedHealthbarPrefab;

    public static GameObject GetSharedHealthbarPrefab()
    {
        if (sharedHealthbarPrefab != null) return sharedHealthbarPrefab;
        foreach (FieldCharacter fc in activeCharacters)
        {
            if (fc != null && fc.healthbarPrefab != null)
            {
                sharedHealthbarPrefab = fc.healthbarPrefab;
                return sharedHealthbarPrefab;
            }
        }
#if UNITY_EDITOR
        sharedHealthbarPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/WorldspaceBar.prefab");
#endif
        return sharedHealthbarPrefab;
    }
    private OverlayTile tilePosition;
    public OverlayTile TilePosition => tilePosition;
    public Vector3 GroundWorldPosition => new Vector3(
        transform.position.x - positionalOffset.x,
        transform.position.y - positionalOffset.y,
        tilePosition != null ? tilePosition.transform.position.z : transform.position.z);
    private OverlayTile targetTile;
    public OverlayTile TargetTile => targetTile;
    [SerializeField] List<OverlayTile> movementOrders;
    private int movementRequestVersion;
    public string internalCharacterName { get; private set; }
    public string unitDisplayName { get; private set; } //determined from province of recruitment probably? like 2nd Dolebin Archers
    [SerializeField] CharacterSpriteHandler spriteHandler;
    public CharacterSpriteHandler SpriteHandler => spriteHandler;
    [SerializeField] UnitBase defaultBase;
    [SerializeField] UnitArmor unitArmor;
    [SerializeField] Weapon unitWeapon;
    private WorldspaceHealthbar healthBar;
    private WorldspaceHealthbar reloadBar;
    public UnitArmor UnitArmor => unitArmor;
    public Weapon UnitWeapon => unitWeapon;
    public int MaximumRangedRange => unit != null ? unit._base.MaximumRangedRange : 0;
    public int FormationFootprint => unit != null && unit._base != null ? unit._base.FormationFootprint : 1;
    public Projectile RangedProjectile { get; private set; }
    public AudioClip MeleeAttackSfx { get; private set; }
    public AudioClip RangedAttackSfx { get; private set; }
    private Unit unit;
    public Unit Unit => unit;
    public int MaxUnitHP => unit.vitality;
    public int UnitHP { get; private set; }
    public bool IsDead => isDead || UnitHP <= 0;
    public bool PlayerControlled; //make private set later
    public BehaviorState CurrentBehavior { get; private set; } = BehaviorState.Idle;
    private FieldCharacter attackTarget;
    private Coroutine attackRoutine;
    private Coroutine idleAnimationRoutine;
    private bool wasWalking;
    private float reloadTimer;
    private float totalReloadDuration;
    public bool IsReloading => reloadTimer > 0f;
    public bool IsExecutingMoveOrder { get; private set; }
    public float MaxMorale { get; private set; } = 50f;
    public float CurrentMorale { get; private set; } = 50f;
    public int Veterancy { get; private set; }
    private float baseBattleMaxMorale = 50f;
    private const float GeneralAuraBaseMoraleBonus = 0.15f;
    public float MaxFatigue { get; private set; } = 100f;
    public float CurrentFatigue { get; private set; } = 100f;
    public float FatigueRatio => MaxFatigue > 0f ? Mathf.Clamp01(CurrentFatigue / MaxFatigue) : 1f;
    public float LowFatigueSeverity => FatigueRatio < LowFatigueThreshold
        ? Mathf.Clamp01((LowFatigueThreshold - FatigueRatio) / LowFatigueThreshold)
        : 0f;
    public float FatigueMoveSpeedMultiplier => 1f - (MaxFatigueMoveSpeedPenalty * LowFatigueSeverity);
    public float FatigueMoraleMultiplier => 1f - (MaxFatigueMoralePenalty * LowFatigueSeverity);
    public float AttackDamageMultiplier { get; private set; } = 1f;
    public bool IsShattered { get; private set; }
    public bool IsRoutingToEdge { get; private set; }
    private Coroutine routRoutine;
    private const float DefaultUnitMorale = 5f;
    private const float MoralePerPoint = 10f;
    private const float MoraleRecoveryPerSecond = 4f;
    private const float ShatteredMoraleRecoveryPerSecond = 8f;
    private const float ShatterRecoveryMoraleRatio = 0.55f;
    private const float FatigueRecoveryPerSecond = 2f;
    private const float FatigueDrainMovePerSecond = 0.75f;
    private const float FatigueDrainCombatPerSecond = 1.25f;
    public const float FatigueAttackCost = 0.6f;
    private const float LowFatigueThreshold = 0.5f;
    private const float MaxFatigueMoveSpeedPenalty = 0.40f;
    private const float MaxFatigueMoralePenalty = 0.35f;
    private const float AllyDeathMoraleShock = 12f;
    private const float UnhitAllyDeathShockMultiplier = 0.2f;
    private const float UnhitMoraleFloorRatio = 0.25f;
    private const int AllyDeathShockRadius = 5;
    private const float GeneralDeathMoraleLossRatio = 0.70f;
    private const float GeneralDeathMinMoraleLoss = 40f;
    private bool isDead;
    private static bool victoryAnnounced;
    private static int enemiesKilled;
    private static int friendlyUnitsKilled;
    private const float rangedAimDelay = 0.5f;
    [SerializeField] private Vector2Int facingDirection = ObjectAnimation.DownRight;
    public Vector2Int FacingDirection => facingDirection;
    public Bounds CollisionBounds => new Bounds(transform.position, Vector3.one * collisionSquareSize);

    public static void ResetBattleAnnouncements()
    {
        victoryAnnounced = false;
        enemiesKilled = 0;
        friendlyUnitsKilled = 0;
        ResetCombatAudioState();
    }
    private static Vector2 positionalOffset = new Vector2(0, 0.25f); //change to make it so character positions reflect properly on the isometric grid
    private const float collisionSquareSize = 0.5f;
    private static readonly HashSet<FieldCharacter> activeCharacters = new HashSet<FieldCharacter>();
    private static readonly HashSet<FieldCharacter> activeGenerals = new HashSet<FieldCharacter>();
    public static IReadOnlyCollection<FieldCharacter> ActiveCharacters => activeCharacters;
    public static int EnemiesKilled => enemiesKilled;
    public static int FriendlyUnitsKilled => friendlyUnitsKilled;
    [SerializeField] private float idleTargetCheckInterval = 0.2f;
    [SerializeField] private int playerPathThreatRange = 10;
    [SerializeField] private int playerAutoAttackRange = 5;
    private const int deathRetargetRange = 10;
    private float idleTargetCheckTimer;
    private float rangedPathFailCooldownUntil;
    public bool IsOnRangedPathCooldown => Time.unscaledTime < rangedPathFailCooldownUntil;
    private float idleSeparationTimer;
    private const float IdleSeparationInterval = 0.35f;
    #endregion
    #region Setup

    //TODO: change in place of selecting deployment area later in development
    [SerializeField] private Vector2Int defaultTilePosition = new Vector2Int(4, 4);

    private static Sprite sharedFootShadowSprite;
    private SpriteRenderer footShadowRenderer;

    private void EnsureFootShadow()
    {
        if (footShadowRenderer != null) return;

        if (sharedFootShadowSprite == null)
        {
            const int w = 24;
            const int h = 12;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            float cx = (w - 1) * 0.5f;
            float cy = (h - 1) * 0.5f;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float dx = (x - cx) / (w * 0.5f);
                    float dy = (y - cy) / (h * 0.5f);
                    bool inside = (dx * dx + dy * dy) <= 1.0f;
                    tex.SetPixel(x, y, inside ? new Color(0.05f, 0.06f, 0.14f, 0.42f) : Color.clear);
                }
            }
            tex.Apply();
            sharedFootShadowSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 32f);
        }

        GameObject shadowObj = new GameObject("FootShadow");
        shadowObj.transform.SetParent(transform, false);
        shadowObj.transform.localPosition = new Vector3(0f, -0.18f, 0f);
        SpriteRenderer sr = shadowObj.AddComponent<SpriteRenderer>();
        sr.sprite = sharedFootShadowSprite;
        sr.sortingLayerName = "FloorDecal";
        sr.sortingOrder = 2;
        footShadowRenderer = sr;
    }

    private void OnEnable()
    {
        activeCharacters.Add(this);
        if (isGeneral)
        {
            activeGenerals.Add(this);
        }
        idleTargetCheckTimer = UnityEngine.Random.Range(0f, Mathf.Max(0.01f, idleTargetCheckInterval));
        idleSeparationTimer = UnityEngine.Random.Range(0f, IdleSeparationInterval);
    }

    private void OnDisable()
    {
        activeCharacters.Remove(this);
        activeGenerals.Remove(this);
    }

    void Start()
    {
        EnsureFootShadow();
        if (unit == null)
        {
            SetupUnit(defaultBase, defaultTilePosition);
        }
    }
    public void SetupUnit(UnitBase uBase, Vector2 tilePosition)
    {
        if (idleAnimationRoutine != null)
        {
            StopCoroutine(idleAnimationRoutine);
            idleAnimationRoutine = null;
        }

        unit = new Unit(uBase);
        if (uBase != null && uBase.BasePrimaryWeapon != null)
        {
            unitWeapon = uBase.BasePrimaryWeapon;
        }
        internalCharacterName = uBase.UnitName; //bubbled up 
        spriteHandler.Setup(uBase.CombatSprites);
        SetFacingDirection(uBase.CombatSprites.Idle.facingDirection);
        RangedProjectile = uBase.RangedProjectile;
        MeleeAttackSfx = uBase.CombatSprites.MeleeAttackSfx;
        RangedAttackSfx = uBase.CombatSprites.RangedAttackSfx;
        StartIdleAnimation();

        UnitHP = MaxUnitHP; //TODO: change to be carryover from campaign map
        isDead = false;
        reloadTimer = 0f;
        totalReloadDuration = 0f;
        reloadBar?.CancelHealthbar();
        Veterancy = 0;
        float baseMorale = uBase != null ? uBase.Morale : DefaultUnitMorale;
        baseBattleMaxMorale = Mathf.Max(20f, baseMorale * MoralePerPoint);
        MaxMorale = baseBattleMaxMorale;
        CurrentMorale = MaxMorale;
        MaxFatigue = 100f;
        CurrentFatigue = MaxFatigue;
        AttackDamageMultiplier = 1f;
        IsShattered = false;

        SetTilePosition(tilePosition);
    }

    private void EnsureHealthBar()
    {
        if (healthBar != null || healthbarPrefab == null || BattleUI.i == null) return;
        healthBar = Instantiate(healthbarPrefab, BattleUI.i.gameObject.transform).GetComponent<WorldspaceHealthbar>();
    }

    public void EnsureReloadBar()
    {
        if (reloadBar != null || !IsRangedUnit || healthbarPrefab == null || BattleUI.i == null) return;
        reloadBar = Instantiate(healthbarPrefab, BattleUI.i.gameObject.transform).GetComponent<WorldspaceHealthbar>();
        if (reloadBar != null)
        {
            reloadBar.SetFillColor(new Color(1f, 0.85f, 0.1f, 1f));
            reloadBar.SetVerticalOffset(26f);
        }
    }

    /// <summary>
    /// Applies general stat impacts to this unit:
    /// Discipline increases morale, Respect increases attack power, and opposing Dread reduces morale.
    /// </summary>
    public void ApplyGeneralStatModifiers(General friendlyGeneral, General enemyGeneral)
    {
        int discipline = friendlyGeneral != null ? friendlyGeneral.GetStatType(StatType.Discipline) : 0;
        int respect = friendlyGeneral != null ? friendlyGeneral.GetStatType(StatType.Respect) : 0;
        int enemyDread = enemyGeneral != null ? enemyGeneral.GetStatType(StatType.Dread) : 0;
        ApplyGeneralStatModifiers(discipline, respect, enemyDread);
    }

    public void ConfigureAsGeneral(General general, int auraRadius = -1)
    {
        isGeneral = true;
        generalName = general;
        if (gameObject.activeInHierarchy)
        {
            activeGenerals.Add(this);
        }
        if (auraRadius > 0)
        {
            generalAuraRadius = auraRadius;
        }
    }

    public void SetVeterancy(int veterancy)
    {
        Veterancy = Mathf.Max(0, veterancy);
        if (unit != null)
        {
            unit.veterancy = Veterancy;
            unit.CalculateStats();
        }

        float baseMorale = (unit != null && unit._base != null ? unit._base.Morale : DefaultUnitMorale)
            + (Veterancy * ZUtilities.VETERANCY_MORALE_BONUS_PER_POINT);
        baseBattleMaxMorale = Mathf.Max(20f, baseMorale * MoralePerPoint);
        MaxMorale = baseBattleMaxMorale;
        CurrentMorale = MaxMorale;
    }

    public void ApplyGeneralStatModifiers(int discipline, int respect, int enemyDread)
    {
        discipline = Mathf.Clamp(discipline, 0, 10);
        respect = Mathf.Clamp(respect, 0, 10);
        enemyDread = Mathf.Clamp(enemyDread, 0, 10);

        float baseMorale = (unit != null && unit._base != null ? unit._base.Morale : DefaultUnitMorale)
            + (Veterancy * ZUtilities.VETERANCY_MORALE_BONUS_PER_POINT);
        float moraleMultiplier = Mathf.Max(
            0.25f,
            1f + (discipline * ZUtilities.DISCIPLINE_MORALE_BONUS_PER_POINT) - (enemyDread * ZUtilities.DREAD_ENEMY_MORALE_PENALTY_PER_POINT));
        baseBattleMaxMorale = Mathf.Max(20f, baseMorale * MoralePerPoint * moraleMultiplier);
        MaxMorale = baseBattleMaxMorale;
        CurrentMorale = MaxMorale;
        AttackDamageMultiplier = Mathf.Max(0.25f, 1f + (respect * ZUtilities.RESPECT_ATTACK_POWER_MULTIPLIER));
    }

    /// <summary>
    /// Applies proximity morale buffs from nearby friendly generals and dread morale debuffs from nearby enemy generals.
    /// </summary>
    public void UpdateGeneralAuraMorale()
    {
        if (isDead)
        {
            return;
        }

        float friendlyBonus = 0f;
        float enemyDreadPenalty = 0f;

        foreach (FieldCharacter other in activeGenerals)
        {
            if (other == null || other.IsDead || !other.IsGeneral)
            {
                continue;
            }

            if (!IsWithinTileRadius(other, other.GeneralAuraRadius))
            {
                continue;
            }

            if (other.PlayerControlled == PlayerControlled)
            {
                int respect = other.AttachedGeneral != null ? other.AttachedGeneral.GetStatType(StatType.Respect) : 0;
                float bonus = GeneralAuraBaseMoraleBonus + (respect * ZUtilities.DISCIPLINE_MORALE_BONUS_PER_POINT);
                if (bonus > friendlyBonus)
                {
                    friendlyBonus = bonus;
                }
            }
            else
            {
                int enemyDread = other.AttachedGeneral != null ? other.AttachedGeneral.GetStatType(StatType.Dread) : 0;
                float penalty = Mathf.Max(0f, enemyDread * ZUtilities.DREAD_ENEMY_MORALE_PENALTY_PER_POINT);
                if (penalty > enemyDreadPenalty)
                {
                    enemyDreadPenalty = penalty;
                }
            }
        }

        float auraMultiplier = Mathf.Max(0.25f, 1f + friendlyBonus - enemyDreadPenalty);
        float effectiveMaxMorale = Mathf.Max(20f, baseBattleMaxMorale * auraMultiplier) * FatigueMoraleMultiplier;
        if (!Mathf.Approximately(effectiveMaxMorale, MaxMorale))
        {
            float ratio = MaxMorale > 0f ? Mathf.Clamp01(CurrentMorale / MaxMorale) : 1f;
            MaxMorale = effectiveMaxMorale;
            CurrentMorale = Mathf.Clamp(MaxMorale * ratio, 0f, MaxMorale);
        }
    }

    private bool IsWithinTileRadius(FieldCharacter other, int radius)
    {
        if (other == null || radius < 0)
        {
            return false;
        }

        if (tilePosition != null && other.TilePosition != null)
        {
            int dx = Mathf.Abs(tilePosition.gridLocation.x - other.TilePosition.gridLocation.x);
            int dy = Mathf.Abs(tilePosition.gridLocation.y - other.TilePosition.gridLocation.y);
            return Mathf.Max(dx, dy) <= radius;
        }

        return Vector3.Distance(transform.position, other.transform.position) <= radius;
    }

    public void UpdateShatteredMoraleRecovery(float scaledDeltaTime)
    {
        if (!IsShattered || isDead)
        {
            return;
        }

        float recoveryThreshold = MaxMorale * ShatterRecoveryMoraleRatio;
        CurrentMorale = Mathf.Min(MaxMorale, CurrentMorale + ShatteredMoraleRecoveryPerSecond * Mathf.Max(0f, scaledDeltaTime));
        if (CurrentMorale >= recoveryThreshold)
        {
            RecoverFromShatter();
        }
    }

    public void RecoverFromShatter()
    {
        if (isDead)
        {
            return;
        }

        float minRecoveryMorale = MaxMorale * ShatterRecoveryMoraleRatio;
        if (CurrentMorale < minRecoveryMorale)
        {
            CurrentMorale = minRecoveryMorale;
        }

        IsShattered = false;
        CurrentBehavior = BehaviorState.Idle;
    }

    public void UpdateFatigue(float scaledDeltaTime)
    {
        if (isDead || scaledDeltaTime <= 0f)
        {
            return;
        }

        if (CurrentBehavior == BehaviorState.Moving)
        {
            CurrentFatigue = Mathf.Max(0f, CurrentFatigue - FatigueDrainMovePerSecond * scaledDeltaTime);
        }
        else if (attackTarget != null || CurrentBehavior == BehaviorState.MeleeAttacking || CurrentBehavior == BehaviorState.RangeAttacking)
        {
            CurrentFatigue = Mathf.Max(0f, CurrentFatigue - FatigueDrainCombatPerSecond * scaledDeltaTime);
        }
        else if (CurrentBehavior == BehaviorState.Idle && !IsShattered)
        {
            CurrentFatigue = Mathf.Min(MaxFatigue, CurrentFatigue + FatigueRecoveryPerSecond * scaledDeltaTime);
        }
    }

    public void ConsumeFatigue(float amount)
    {
        if (isDead || amount <= 0f)
        {
            return;
        }

        CurrentFatigue = Mathf.Max(0f, CurrentFatigue - amount);
    }

    private IEnumerator PlayIdleAnimationWhenIdle()
    {
        while (!isDead && spriteHandler != null && spriteHandler.HasIdleSprites)
        {
            if (CurrentBehavior == BehaviorState.Idle)
            {
                yield return spriteHandler.PlayIdleAnimationCycle();
            }
            else
            {
                yield return null;
            }
        }

        idleAnimationRoutine = null;
    }

    private void StartIdleAnimation()
    {
        if (!isDead && gameObject.activeInHierarchy && idleAnimationRoutine == null && spriteHandler != null && spriteHandler.HasIdleSprites)
        {
            idleAnimationRoutine = StartCoroutine(PlayIdleAnimationWhenIdle());
        }
    }

    private void StopIdleAnimation()
    {
        if (idleAnimationRoutine != null)
        {
            StopCoroutine(idleAnimationRoutine);
            idleAnimationRoutine = null;
        }
    }
    #endregion
    #region Tile Movement
    public void SetTilePosition(Vector2 tilePosition)
    {
        // null check for map manager
        if (MapManager.i == null)
        {
            Debug.LogError("MapManager instance not found when setting up field character.");
            return;
        }

        //check to see if a tile exists at this position
        if (!MapManager.i.TryGetOverlayTile(tilePosition, out OverlayTile currentTile))
        {
            Debug.LogError($"No overlay tile found at tile position {tilePosition}.");
            return;
        }

        this.tilePosition = currentTile;
        targetTile = currentTile;

        if (currentTile != null)
            currentTile.SetRestingObject(this); //set the current tile as its resting object

        transform.position = (Vector2)currentTile.transform.position + positionalOffset;
    }
    /// <summary>
    /// Receives a list of overlay tiles for movement, and then calls FollowPath to lerp to each of those tiles.
    /// </summary>
    /// <param name="tiles"></param>
    public IEnumerator setMoveOrders(List<OverlayTile> tiles)
    {
        int requestVersion = SetMoveOrders(tiles);
        yield return FollowPath(requestVersion);
    }

    public int SetMoveOrders(List<OverlayTile> tiles)
    {
        movementOrders = tiles;
        return ++movementRequestVersion;
    }

    private void SetFacingDirection(Vector2Int direction)
    {
        if (direction == Vector2Int.zero)
        {
            return;
        }

        Vector2Int normalizedDirection = ObjectAnimation.NormalizeDirection(direction);
        if (CurrentBehavior == BehaviorState.Moving
            && normalizedDirection != facingDirection
            && GlobalEditorSettings.i.RichDebugLogs)
        {
            Debug.Log($"{internalCharacterName} is turning from {facingDirection} to {normalizedDirection} while moving at {transform.position}.");
        }

        facingDirection = normalizedDirection;
        spriteHandler?.SetFacingDirection(facingDirection);
    }

    private void SetFacingDirectionFromGrid(Vector2Int gridDirection)
    {
        if (gridDirection == Vector2Int.zero)
        {
            return;
        }

        // Grid +X/+Y project to screen UpRight/UpLeft respectively.
        Vector2Int animationDirection = new Vector2Int(
            gridDirection.x - gridDirection.y,
            gridDirection.x + gridDirection.y
        );
        SetFacingDirection(animationDirection);
    }

    private void FaceTile(OverlayTile tile)
    {
        if (tile != null && tilePosition != null)
        {
            SetFacingDirectionFromGrid(tile.gridLocation - tilePosition.gridLocation);
        }
    }

    public bool IsMovementRequestCurrent(int requestVersion)
    {
        return requestVersion == movementRequestVersion;
    }

    [SerializeField] private float baseMoveSpeed = 6f;
    [SerializeField] private float enemyAggroRange = 6f;
    [SerializeField] private AnimationCurve movementEase = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    private float formationMoveSpeedOverride;
    private float BaseMoveSpeed => unit != null ? baseMoveSpeed + (unit.agility * 0.5f) : baseMoveSpeed;
    private float EffectiveIndividualMoveSpeed => BaseMoveSpeed * FatigueMoveSpeedMultiplier;
    public float CurrentMoveSpeed => formationMoveSpeedOverride > 0f ? formationMoveSpeedOverride : EffectiveIndividualMoveSpeed;

    public void SetFormationMoveSpeed(float speed)
    {
        formationMoveSpeedOverride = Mathf.Max(0f, speed);
    }

    public void ClearFormationMoveSpeed()
    {
        formationMoveSpeedOverride = 0f;
    }

    public float MoveSpeedForFormation(List<FieldCharacter> group)
    {
        float slowest = EffectiveIndividualMoveSpeed;

        if (group == null || group.Count == 0)
        {
            return slowest;
        }

        foreach (FieldCharacter member in group)
        {
            if (member == null)
            {
                continue;
            }

            float memberSpeed = member.EffectiveIndividualMoveSpeed;
            if (memberSpeed < slowest)
            {
                slowest = memberSpeed;
            }
        }

        return slowest;
    }

    public FieldCharacter AttackTarget => attackTarget;
    public bool IsAIFormationControlled { get; set; }
    public bool IsSynchronizedAIVolleyUnit { get; set; }

    private void Update()
    {
        if (unit == null || !gameObject.activeInHierarchy)
        {
            return;
        }

        if (healthBar != null && healthBar.barPrompted)
        {
            healthBar.UpdateBarPosition(transform.position);
        }

        if (reloadBar != null && reloadBar.barPrompted)
        {
            reloadBar.UpdateBarPosition(transform.position);
        }

        if (BattleManager.i != null && BattleManager.i.battleSpeed <= 0)
        {
            return;
        }

        UpdateReloadTimer();

        if (CurrentBehavior == BehaviorState.Moving)
        {
            if (!wasWalking)
            {
                spriteHandler?.ResetWalkingAnimation();
                wasWalking = true;
            }

            spriteHandler?.UpdateWalkingAnimation(facingDirection, Time.deltaTime);
        }
        else if (wasWalking)
        {
            wasWalking = false;
            spriteHandler?.ResetWalkingAnimation();
        }

        float timeScale = BattleManager.i != null ? BattleManager.i.TimeScaleMultiplier : 1f;
        float scaledDeltaTime = Time.deltaTime * Mathf.Max(1f, timeScale);

        UpdateFatigue(scaledDeltaTime);
        UpdateGeneralAuraMorale();

        if (IsShattered)
        {
            if (routRoutine == null)
            {
                UpdateShatteredMoraleRecovery(scaledDeltaTime);
            }
            return;
        }

        CheckForCloseTargetClash();

        if (CurrentBehavior == BehaviorState.Idle && attackTarget == null && CurrentMorale < MaxMorale)
        {
            CurrentMorale = Mathf.Min(MaxMorale, CurrentMorale + MoraleRecoveryPerSecond * scaledDeltaTime);
        }

        if (CurrentBehavior == BehaviorState.Idle && attackTarget == null && !IsExecutingMoveOrder)
        {
            TrySeparateFromStackedTile();
        }

        if (PlayerControlled)
        {
            if (attackTarget == null && !IsExecutingMoveOrder && ShouldCheckForIdleTarget())
            {
                FieldCharacter attacker = CurrentBehavior == BehaviorState.Moving
                    ? FindNearestEnemyNearMovementPath()
                    : FindNearestAttackingEnemy();
                if (attacker != null)
                {
                    SetAttackTarget(attacker);
                }
            }

            return;
        }

        if (attackTarget != null)
        {
            if (attackTarget.UnitHP <= 0)
            {
                attackTarget = null;
                CurrentBehavior = BehaviorState.Idle;
                return;
            }

            int targetDistance = GetTileDistanceTo(attackTarget);
            float retainRange = IsRanged ? Mathf.Max(enemyAggroRange, MaximumRangedRange) : enemyAggroRange;
            float maxRetainRange = IsRanged ? Mathf.Max(enemyAggroRange * 2, MaximumRangedRange) : enemyAggroRange * 2;
            if (targetDistance <= retainRange)
            {
                if (CurrentBehavior == BehaviorState.Idle && !(IsRanged && IsSynchronizedAIVolleyUnit))
                {
                    SetAttackTarget(attackTarget);
                }
                return;
            }

            if (targetDistance > maxRetainRange)
            {
                attackTarget = null;
                CurrentBehavior = BehaviorState.Idle;
            }

            return;
        }

        if (ShouldCheckForIdleTarget())
        {
            if (IsRanged && (IsOnRangedPathCooldown || IsSynchronizedAIVolleyUnit))
            {
                return;
            }

            FieldCharacter nearestPlayerTarget = FindNearestPlayerTarget();
            float effectiveAggroRange = IsRanged
                ? Mathf.Max(enemyAggroRange, MaximumRangedRange)
                : (IsAIFormationControlled ? Mathf.Min(3f, enemyAggroRange) : enemyAggroRange);
            if (nearestPlayerTarget != null && GetTileDistanceTo(nearestPlayerTarget) <= effectiveAggroRange)
            {
                IsAIFormationControlled = false;
                SetAttackTarget(nearestPlayerTarget);
            }
        }

    }

    public void StartRangedReloadCooldown()
    {
        if (IsReloading)
        {
            return;
        }

        float baseReload = unit != null && unit._base != null ? unit._base.ReloadTime : 0f;
        float reloadAnimationDuration = spriteHandler != null && spriteHandler.HasReloadAnimation
            ? spriteHandler.ReloadAnimationDuration
            : 0f;
        float duration = Mathf.Max(baseReload, reloadAnimationDuration);
        if (duration <= 0f)
        {
            return;
        }

        totalReloadDuration = duration;
        reloadTimer = duration;

        EnsureReloadBar();
        if (reloadBar != null)
        {
            reloadBar.PromptHealthbar();
            reloadBar.UpdateBarFill(0f);
            reloadBar.UpdateBarPosition(transform.position);
        }
    }

    private void UpdateReloadTimer()
    {
        if (reloadTimer <= 0f)
        {
            return;
        }

        if (MouseController.i != null && MouseController.i.MovementPaused)
        {
            return;
        }

        float timeScale = BattleManager.i != null ? BattleManager.i.TimeScaleMultiplier : 1f;
        reloadTimer -= Time.deltaTime * Mathf.Max(1f, timeScale);
        if (reloadTimer <= 0f)
        {
            reloadTimer = 0f;
            reloadBar?.CancelHealthbar();
            return;
        }

        if (reloadBar != null && totalReloadDuration > 0f)
        {
            float progress = Mathf.Clamp01(1f - (reloadTimer / totalReloadDuration));
            reloadBar.UpdateBarFill(progress);
        }
    }

    private bool ShouldCheckForIdleTarget()
    {
        idleTargetCheckTimer -= Time.deltaTime;
        if (idleTargetCheckTimer > 0f)
        {
            return false;
        }

        idleTargetCheckTimer = Mathf.Max(0.01f, idleTargetCheckInterval);
        return true;
    }

    public int GetTileDistanceTo(FieldCharacter other)
    {
        if (other == null || TilePosition == null || other.TilePosition == null)
        {
            return int.MaxValue;
        }

        Vector2Int a = TilePosition.gridLocation;
        Vector2Int b = other.TilePosition.gridLocation;
        return Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));
    }

    #endregion
    #region MapObject and HP implementation

    private const float SideFlankDamageMultiplier = 1.5f;
    private const float SideFlankMaxAbsDot = 0.5f;

    /// <summary>
    /// Returns true when an attack originating at <paramref name="attackerWorldPosition"/> hits
    /// this character from its left or right flank (roughly perpendicular to <see cref="facingDirection"/>).
    /// </summary>
    public bool IsSidewaysFlankFrom(Vector3 attackerWorldPosition)
    {
        if (facingDirection == Vector2Int.zero)
        {
            return false;
        }

        Vector2 toAttacker = attackerWorldPosition - transform.position;
        if (toAttacker.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        Vector2 forward = ((Vector2)facingDirection).normalized;
        return Mathf.Abs(Vector2.Dot(forward, toAttacker.normalized)) <= SideFlankMaxAbsDot;
    }

    /// <summary>
    /// Function for taking damage for a FieldCharacter.
    /// </summary>
    /// <param name="baseDamage"></param>
    /// <param name="damageType"></param>
    /// <returns></returns>
    public IEnumerator TakeDamage(int baseDamage, DamageType damageType)
    {
        return TakeDamage(baseDamage, damageType, null);
    }

    public IEnumerator TakeDamage(int baseDamage, DamageType damageType, Vector3? attackerWorldPosition)
    {
        if (!PlayerControlled
            && attackerWorldPosition.HasValue
            && baseDamage > 0
            && IsSidewaysFlankFrom(attackerWorldPosition.Value))
        {
            baseDamage = Mathf.Max(baseDamage + 1, Mathf.RoundToInt(baseDamage * SideFlankDamageMultiplier));
        }

        switch (damageType)
        {
            case DamageType.Blunt:
                baseDamage -= unitArmor.padding;
                break;
            case DamageType.Slash:
                baseDamage -= unitArmor.mail;
                break;
            case DamageType.Pierce:
                baseDamage -= unitArmor.plating;
                break;
            default:
                break;
        }

        if (baseDamage < 0) return null; //no damage taken if below armor threshold

        //if UnitHP is currently maximum, prompt the healthbar. Otherwise just update the healthbar.
        EnsureHealthBar();
        if (healthBar != null)
        {
            if (UnitHP == MaxUnitHP) healthBar.PromptHealthbar();
            healthBar.UpdateBarFill((float)UnitHP / MaxUnitHP); //cast to prevent rounding
        }

        UnitHP -= baseDamage;
        if (tilePosition != null)
        {
            BattlefieldMudManager.i?.RecordConflictAt(tilePosition.gridLocation, 1);
        }

        if (GlobalEditorSettings.i.RichDebugLogs) Debug.Log($"{internalCharacterName} took {baseDamage} damage, remaining HP: {UnitHP}");

        if (UnitHP <= 0)
        {
            UnitHP = 0;
            FieldUnitDeath();
        }
        else
        {
            spriteHandler?.StartHitFlash();

            if (baseDamage > 0 && !IsShattered)
            {
                float hpRatioLost = MaxUnitHP > 0 ? (float)baseDamage / MaxUnitHP : 0.2f;
                float pressureMultiplier = 1f;
                if (UnitHP < MaxUnitHP * 0.4f)
                {
                    pressureMultiplier *= 1.4f;
                }
                if (activeMeleeAttackCountByTarget.TryGetValue(this, out int attackers) && attackers > 1)
                {
                    pressureMultiplier *= 1.3f;
                }

                Vector2Int? threatLoc = attackTarget != null && attackTarget.TilePosition != null
                    ? attackTarget.TilePosition.gridLocation
                    : (Vector2Int?)null;
                ApplyMoraleLoss(hpRatioLost * 60f * pressureMultiplier, threatLoc);
            }
        }
        return null;
    }

    public void ApplyMoraleLoss(float amount, Vector2Int? threatGridLocation = null)
    {
        if (isDead || IsShattered || amount <= 0f)
        {
            return;
        }

        CurrentMorale = Mathf.Max(0f, CurrentMorale - amount);
        if (CurrentMorale <= 0f)
        {
            TriggerMoraleShatter(threatGridLocation);
        }
    }

    private void ApplyMoraleShockWithFloor(float amount, float minMoraleFloor, Vector2Int? threatGridLocation = null)
    {
        if (isDead || IsShattered || amount <= 0f)
        {
            return;
        }

        if (minMoraleFloor > 0f)
        {
            CurrentMorale = Mathf.Max(minMoraleFloor, CurrentMorale - amount);
            return;
        }

        ApplyMoraleLoss(amount, threatGridLocation);
    }

    public bool AllowPassthrough(FieldCharacter passing)
    {
        return passing.PlayerControlled == this.PlayerControlled; //if both are playercontrolled of both are not.
    }

    public enum BehaviorState
    {
        Idle,
        Moving,
        MeleeAttacking,
        RangeAttacking,
        Limbo //when a unit is temporarily stuck, wait for a surrounding tile to be cleared to allow for safe movement
    }

    private void FieldUnitDeath()
    {
        if (isDead)
        {
            return;
        }

        isDead = true;
        IsShattered = false;
        activeGenerals.Remove(this);
        ReleaseAttackTile(attackTarget);
        if (tilePosition != null && ReferenceEquals(tilePosition.RestingObject, this))
        {
            tilePosition.ClearRestingObject();
        }
        if (routRoutine != null)
        {
            StopCoroutine(routRoutine);
            routRoutine = null;
        }

        Vector2Int? deathThreatLoc = attackTarget != null && attackTarget.TilePosition != null
            ? attackTarget.TilePosition.gridLocation
            : (tilePosition != null ? tilePosition.gridLocation : (Vector2Int?)null);
        if (isGeneral)
        {
            foreach (FieldCharacter character in activeCharacters)
            {
                if (character == null || character == this || character.IsDead || character.IsShattered || character.PlayerControlled != PlayerControlled)
                {
                    continue;
                }

                float generalShock = Mathf.Max(GeneralDeathMinMoraleLoss, character.MaxMorale * GeneralDeathMoraleLossRatio);
                character.ApplyMoraleLoss(generalShock, deathThreatLoc);
            }
        }
        else if (tilePosition != null)
        {
            foreach (FieldCharacter character in activeCharacters)
            {
                if (character == null || character == this || character.IsDead || character.IsShattered || character.PlayerControlled != PlayerControlled)
                {
                    continue;
                }
                if (GetTileDistanceTo(character) <= AllyDeathShockRadius)
                {
                    bool unhit = character.UnitHP >= character.MaxUnitHP;
                    float shock = unhit
                        ? AllyDeathMoraleShock * UnhitAllyDeathShockMultiplier
                        : AllyDeathMoraleShock;
                    float floor = unhit ? character.MaxMorale * UnhitMoraleFloorRatio : 0f;
                    character.ApplyMoraleShockWithFloor(shock, floor, deathThreatLoc);
                }
            }
        }
        float effectiveSurrenderChance = unit != null && unit._base != null
            ? Mathf.Clamp01(unit._base.SurrenderChance + (IsShattered ? 0.15f : 0f))
            : 0f;
        bool surrendered = effectiveSurrenderChance > 0f && UnityEngine.Random.value < effectiveSurrenderChance;
        if (surrendered)
        {
            BattleManager.i?.RegisterPrisoner(this);
            if (GlobalEditorSettings.i.RichDebugLogs)
            {
                Debug.Log($"{internalCharacterName} surrendered and was added to the prisoner ledger.");
            }
        }

        if (PlayerControlled)
        {
            friendlyUnitsKilled++;
        }
        else
        {
            enemiesKilled++;
        }

        List<FieldCharacter> unitsTargetingThis = new List<FieldCharacter>();
        foreach (FieldCharacter character in activeCharacters)
        {
            if (character != null && character.attackTarget == this)
            {
                unitsTargetingThis.Add(character);
            }
        }
        onFieldCharacterDied?.Invoke(this);

        if (tilePosition != null)
        {
            tilePosition.ClearRestingObject();
            tilePosition.HideTile();
            tilePosition = null;
        }

        if (movementOrders != null)
        {
            movementOrders.Clear();
        }

        if (spriteHandler != null)
        {
            spriteHandler.StopHitFlash();
            StopIdleAnimation();
            if (spriteHandler.HasDyingAnimation)
            {
                StartCoroutine(PlayDyingAnimationAndDisable());
            }
            else
            {
                spriteHandler.gameObject.SetActive(false);
            }
        }

        if (attackRoutine != null)
        {
            StopCoroutine(attackRoutine);
            attackRoutine = null;
        }

        CurrentBehavior = BehaviorState.Idle;
        attackTarget = null;

        if (isGeneral)
        {
            string displayGeneralName = generalName != null && !string.IsNullOrWhiteSpace(generalName.FullName)
                ? generalName.FullName.Trim()
                : internalCharacterName;
            BattlefieldAnnouncer.i?.BattlefieldAnnouncement($"General {displayGeneralName} has died");
            BattleManager.i?.NotifyGeneralDied(this);
        }

        if (GlobalEditorSettings.i.RichDebugLogs) Debug.Log("Unit should die here");
        
        //deactivate health bar so it no longer shows onscreen
        healthBar?.CancelHealthbar();
        reloadBar?.CancelHealthbar();

        BattleManager.i?.OnUnitDied(this);
        if (tilePosition != null)
        {
            BattlefieldMudManager.i?.RecordConflictAt(tilePosition.gridLocation, 3);
        }

        foreach (FieldCharacter unitTargetingThis in unitsTargetingThis)
        {
            if (unitTargetingThis != null && unitTargetingThis.gameObject.activeInHierarchy)
            {
                unitTargetingThis.SetAttackTarget(
                    unitTargetingThis.FindNearestEnemyWithinRange(deathRetargetRange));
            }
        }

    }

    /// <summary>
    /// Removes this unit from combat as a prisoner without counting it as a battle fatality.
    /// </summary>
    /// <summary>
    /// Forces this unit into a total rout toward the nearest edge of the screen/map, then despawns it.
    /// </summary>
    public void BeginTotalRoutToEdge()
    {
        if (isDead || IsRoutingToEdge)
        {
            return;
        }

        IsShattered = true;
        IsRoutingToEdge = true;
        IsExecutingMoveOrder = false;
        attackTarget = null;
        CurrentBehavior = BehaviorState.Moving;

        if (attackRoutine != null)
        {
            StopCoroutine(attackRoutine);
            attackRoutine = null;
        }

        if (routRoutine != null)
        {
            StopCoroutine(routRoutine);
            routRoutine = null;
        }

        if (movementOrders != null)
        {
            movementOrders.Clear();
        }

        if (tilePosition != null)
        {
            tilePosition.ClearRestingObject();
            tilePosition.HideTile();
            tilePosition = null;
        }

        Vector3 edgeTarget = ResolveRoutEdgeWorldPosition();
        routRoutine = StartCoroutine(RoutToEdgeAndDespawnRoutine(edgeTarget));
    }

    private Vector3 ResolveRoutEdgeWorldPosition()
    {
        Camera cam = Camera.main;
        if (cam != null)
        {
            Vector3 vp = cam.WorldToViewportPoint(transform.position);
            float distLeft = Mathf.Abs(vp.x);
            float distRight = Mathf.Abs(1f - vp.x);
            float distBottom = Mathf.Abs(vp.y);
            float distTop = Mathf.Abs(1f - vp.y);
            float minDist = Mathf.Min(Mathf.Min(distLeft, distRight), Mathf.Min(distBottom, distTop));

            Vector3 targetVp = vp;
            if (Mathf.Approximately(minDist, distLeft)) targetVp.x = -0.1f;
            else if (Mathf.Approximately(minDist, distRight)) targetVp.x = 1.1f;
            else if (Mathf.Approximately(minDist, distBottom)) targetVp.y = -0.1f;
            else targetVp.y = 1.1f;

            Vector3 worldTarget = cam.ViewportToWorldPoint(targetVp);
            worldTarget.z = transform.position.z;
            return worldTarget;
        }

        return transform.position + Vector3.right * 15f;
    }

    private IEnumerator RoutToEdgeAndDespawnRoutine(Vector3 targetWorldPos)
    {
        float routSpeed = Mathf.Max(0.45f, (BaseMoveSpeed / moveSpeedConstant) * 1.35f);
        Vector2 delta = (Vector2)(targetWorldPos - transform.position);
        if (delta.sqrMagnitude > 0.001f)
        {
            SetFacingDirection(new Vector2Int(
                delta.x >= 0f ? 1 : -1,
                delta.y >= 0f ? 1 : -1));
        }

        while (!isDead && Vector2.Distance(transform.position, targetWorldPos) > 0.15f)
        {
            float timeScale = BattleManager.i != null ? Mathf.Max(0f, BattleManager.i.TimeScaleMultiplier) : 1f;
            float dt = Time.deltaTime * timeScale;
            float step = routSpeed * dt;
            transform.position = Vector3.MoveTowards(transform.position, targetWorldPos, step);
            spriteHandler?.UpdateWalkingAnimation(facingDirection, dt);
            yield return null;
        }

        DespawnFromRout();
    }

    public void DespawnFromRout()
    {
        if (isDead)
        {
            return;
        }

        isDead = true;
        IsRoutingToEdge = false;
        IsExecutingMoveOrder = false;
        CurrentBehavior = BehaviorState.Idle;
        attackTarget = null;
        routRoutine = null;

        if (healthBar != null)
        {
            healthBar.CancelHealthbar();
            healthBar = null;
        }

        if (reloadBar != null)
        {
            reloadBar.CancelHealthbar();
            reloadBar = null;
        }

        if (spriteHandler != null)
        {
            spriteHandler.StopHitFlash();
            StopIdleAnimation();
            spriteHandler.gameObject.SetActive(false);
        }

        onFieldCharacterDied?.Invoke(this);
        BattleManager.i?.OnUnitDied(this);
        gameObject.SetActive(false);
    }

    public void SurrenderUnit()
    {
        if (isDead)
        {
            return;
        }

        isDead = true;
        IsExecutingMoveOrder = false;
        IsShattered = true;

        if (reloadBar != null)
        {
            reloadBar.CancelHealthbar();
            reloadBar = null;
        }

        if (healthBar != null)
        {
            healthBar.CancelHealthbar();
            healthBar = null;
        }

        if (routRoutine != null)
        {
            StopCoroutine(routRoutine);
            routRoutine = null;
        }

        if (attackRoutine != null)
        {
            StopCoroutine(attackRoutine);
            attackRoutine = null;
        }

        if (tilePosition != null)
        {
            tilePosition.ClearRestingObject();
            tilePosition.HideTile();
            tilePosition = null;
        }

        if (movementOrders != null)
        {
            movementOrders.Clear();
        }

        if (spriteHandler != null)
        {
            spriteHandler.StopHitFlash();
            StopIdleAnimation();
            spriteHandler.gameObject.SetActive(false);
        }

        CurrentBehavior = BehaviorState.Idle;
        attackTarget = null;
        onFieldCharacterDied?.Invoke(this);
    }

    private IEnumerator PlayDyingAnimationAndDisable()
    {
        yield return spriteHandler.PlayDyingAnimation();
        if (spriteHandler != null)
        {
            spriteHandler.gameObject.SetActive(false);
        }
    }

    private bool EnemyDeathCheck()
    {
        foreach (FieldCharacter character in activeCharacters)
        {
            if (character != null
                && character != this
                && character.unit != null
                && !character.PlayerControlled
                && !character.IsDead)
            {
                return false;
            }
        }

        return true;
    }

    public WorldObjectPreviewData ExposeObjectInfo()
    {
        return new WorldObjectPreviewData(unit._base.UnitName, unit._base.PortraitSprite, unit._base.UnitDescription, (float)UnitHP / (float)MaxUnitHP, (int)MaxUnitHP);
    }
    #endregion
}