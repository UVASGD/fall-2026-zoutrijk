using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Tilemaps;

public class ProjectileInstance : MonoBehaviour
{
    private FieldCharacter target;
    private DamageType damageType;
    private int damage;
    private int splashRadius;
    private bool attackerPlayerControlled;
    private float travelDuration;
    private TileBase craterTile;
    private StructureData craterStructure;
    private bool isBombardProjectile;
    private bool isFlamingAndSmoking;
    private ParticleSystem impactParticlesPrefab;
    private Vector2Int impactGridLocation;
    private Vector3 impactWorldPosition;
    private bool hasFixedImpactPoint;

    private static StructureData cachedProceduralCraterStructure;
    private static StructureData cachedResourceCraterStructure;
    private static bool attemptedResourceCraterLoad;
    private static Texture2D cachedCraterTexture;
    private static Sprite cachedCraterSprite;
    private static Texture2D cachedSmokeTexture;
    private static Material cachedSmokeMaterial;
    private static Texture2D cachedArrowTrailTexture;
    private static Material cachedArrowTrailMaterial;
    private static Texture2D cachedCannonballTexture;
    private static Sprite cachedCannonballSprite;
    private static Material cachedImpactParticleMaterial;
    private static readonly List<OverlayTile> splashTileCandidatesScratch = new List<OverlayTile>();
    private static readonly List<FieldCharacter> impactTargetsScratch = new List<FieldCharacter>();

    private static readonly Stack<ProjectileInstance> pool = new Stack<ProjectileInstance>();
    private const int MaxPoolSize = 256;
    private static ProceduralCityGenerator cachedCityGenerator;
    private static Gradient cachedBombardTrailGradient;
    private static Gradient cachedArrowTrailGradient;
    private static Gradient cachedSmokeColorGradient;
    private static AnimationCurve cachedImpactSizeCurve;
    private static AnimationCurve cachedSmokeSizeCurve;

    private SpriteRenderer cachedSpriteRenderer;
    private TrailRenderer arrowTrailRenderer;
    private GameObject trailObject;
    private ParticleSystem trailSystem;
    private bool isPooledInstance;
    private bool isTraveling;
    private bool isLingering;
    private float travelElapsed;
    private float lingerRemaining;
    private Vector3 travelStartPosition;
    private float travelArcHeight;

    public static ProjectileInstance Spawn(Vector3 position)
    {
        while (pool.Count > 0)
        {
            ProjectileInstance pooled = pool.Pop();
            if (pooled != null)
            {
                pooled.transform.position = position;
                pooled.gameObject.SetActive(true);
                return pooled;
            }
        }

        GameObject projectileObject = new GameObject("Projectile");
        projectileObject.transform.position = position;
        ProjectileInstance instance = projectileObject.AddComponent<ProjectileInstance>();
        instance.isPooledInstance = true;
        return instance;
    }

    public void Initialize(
        Projectile projectile,
        FieldCharacter target,
        DamageType damageType,
        bool attackerPlayerControlled,
        float travelDuration,
        float damageMultiplier = 1f,
        OverlayTile explicitTargetTile = null,
        int? overrideSplashRadius = null)
    {
        this.target = target;
        this.damageType = damageType;
        damage = Mathf.Max(1, Mathf.RoundToInt(projectile.Damage * Mathf.Max(0.1f, damageMultiplier)));
        splashRadius = overrideSplashRadius.HasValue ? Mathf.Max(0, overrideSplashRadius.Value) : projectile.SplashRadius;
        craterTile = projectile.CraterTile;
        craterStructure = projectile.CraterStructure;
        isBombardProjectile = projectile.LeaveCraterOnImpact;
        isFlamingAndSmoking = projectile.FlamingAndSmoking;
        impactParticlesPrefab = projectile.ImpactParticlesPrefab;
        this.attackerPlayerControlled = attackerPlayerControlled;
        this.travelDuration = Mathf.Max(0.01f, travelDuration);

        ResolveImpactPoint(explicitTargetTile);

        if (cachedSpriteRenderer == null)
        {
            cachedSpriteRenderer = GetComponent<SpriteRenderer>();
            if (cachedSpriteRenderer == null)
            {
                cachedSpriteRenderer = gameObject.AddComponent<SpriteRenderer>();
            }
        }

        cachedSpriteRenderer.enabled = true;
        cachedSpriteRenderer.sprite = isBombardProjectile
            ? GetOrCreateCannonballSprite()
            : projectile.Sprite;
        cachedSpriteRenderer.sortingLayerName = "Wall";
        cachedSpriteRenderer.sortingOrder = 60;

        if (isBombardProjectile && hasFixedImpactPoint)
        {
            float dist = Vector3.Distance(transform.position, impactWorldPosition);
            this.travelDuration = Mathf.Clamp(dist * 0.03f, 0.35f, 0.85f);
        }

        if (!hasFixedImpactPoint)
        {
            FinishOrReturnToPool();
            return;
        }

        AttachFlightTrailParticles();
        travelStartPosition = transform.position;
        travelArcHeight = isBombardProjectile
            ? Mathf.Clamp(Vector3.Distance(travelStartPosition, impactWorldPosition) * 0.14f, 0.4f, 2.5f)
            : 0f;
        travelElapsed = 0f;
        isTraveling = true;
        isLingering = false;
        lingerRemaining = 0f;
    }

    private void ResolveImpactPoint(OverlayTile explicitTargetTile = null)
    {
        OverlayTile anchorTile = explicitTargetTile != null ? explicitTargetTile : (target != null ? target.TilePosition : null);
        if (anchorTile == null)
        {
            if (target == null)
            {
                hasFixedImpactPoint = false;
                return;
            }

            impactWorldPosition = target.transform.position;
            hasFixedImpactPoint = true;
            return;
        }

        if (MapManager.i == null)
        {
            impactGridLocation = anchorTile.gridLocation;
            impactWorldPosition = anchorTile.transform.position;
            hasFixedImpactPoint = true;
            return;
        }

        Vector2Int center = anchorTile.gridLocation;
        if (splashRadius <= 0)
        {
            impactGridLocation = center;
            impactWorldPosition = anchorTile.transform.position;
            hasFixedImpactPoint = true;
            return;
        }

        splashTileCandidatesScratch.Clear();
        for (int dx = -splashRadius; dx <= splashRadius; dx++)
        {
            for (int dy = -splashRadius; dy <= splashRadius; dy++)
            {
                if (MapManager.i.TryGetOverlayTile(new Vector2Int(center.x + dx, center.y + dy), out OverlayTile tile) && tile != null)
                {
                    splashTileCandidatesScratch.Add(tile);
                }
            }
        }

        OverlayTile chosenTile = splashTileCandidatesScratch.Count > 0
            ? splashTileCandidatesScratch[Random.Range(0, splashTileCandidatesScratch.Count)]
            : anchorTile;

        impactGridLocation = chosenTile.gridLocation;
        impactWorldPosition = chosenTile.transform.position;
        hasFixedImpactPoint = true;
    }

    private void Update()
    {
        if (isTraveling)
        {
            float timeScale = BattleManager.i != null ? Mathf.Max(1f, BattleManager.i.TimeScaleMultiplier) : 1f;
            travelElapsed += Time.deltaTime * timeScale;
            if (travelElapsed < travelDuration)
            {
                float t = Mathf.Clamp01(travelElapsed / travelDuration);
                Vector3 pos = Vector3.Lerp(travelStartPosition, impactWorldPosition, t);
                if (travelArcHeight > 0f)
                {
                    pos.y += Mathf.Sin(t * Mathf.PI) * travelArcHeight;
                }
                transform.position = pos;
                return;
            }

            isTraveling = false;
            transform.position = impactWorldPosition;
            ReleaseFlightTrailParticles();
            ApplyImpactDamage();
            SpawnImpactParticles();
            DestroyWallsAndGatesInBlast();
            PlaceCraterTile();
            if (WheatFireManager.i != null)
            {
                if (splashRadius > 0)
                {
                    WheatFireManager.i.TryIgniteNearGridPosition(impactGridLocation, 1, attackerPlayerControlled);
                }
                else
                {
                    WheatFireManager.i.TryIgniteAtGridPosition(impactGridLocation, attackerPlayerControlled);
                }
            }

            if (arrowTrailRenderer != null && arrowTrailRenderer.enabled)
            {
                if (cachedSpriteRenderer != null)
                {
                    cachedSpriteRenderer.enabled = false;
                }
                isLingering = true;
                lingerRemaining = 0.14f;
                return;
            }

            FinishOrReturnToPool();
            return;
        }

        if (isLingering)
        {
            lingerRemaining -= Time.deltaTime;
            if (lingerRemaining <= 0f)
            {
                isLingering = false;
                FinishOrReturnToPool();
            }
        }
    }

    private void FinishOrReturnToPool()
    {
        isTraveling = false;
        isLingering = false;
        target = null;

        if (arrowTrailRenderer != null)
        {
            arrowTrailRenderer.emitting = false;
            arrowTrailRenderer.Clear();
            arrowTrailRenderer.enabled = false;
        }

        if (isPooledInstance && pool.Count < MaxPoolSize)
        {
            gameObject.SetActive(false);
            pool.Push(this);
            return;
        }

        Destroy(gameObject);
    }

    private void ApplyImpactDamage()
    {
        if (splashRadius <= 0)
        {
            if (target != null && target.gameObject.activeInHierarchy && !target.IsDead)
            {
                target.TakeDamage(damage, damageType, travelStartPosition);
            }
            return;
        }

        impactTargetsScratch.Clear();
        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character != null
                && character.gameObject.activeInHierarchy
                && !character.IsDead
                && character.TilePosition != null
                && (attackerPlayerControlled || character == target || character.PlayerControlled != attackerPlayerControlled)
                && IsInTwoByTwoImpactArea(character.TilePosition.gridLocation))
            {
                impactTargetsScratch.Add(character);
            }
        }

        for (int i = 0; i < impactTargetsScratch.Count; i++)
        {
            impactTargetsScratch[i].TakeDamage(damage, damageType, travelStartPosition);
        }
        impactTargetsScratch.Clear();
    }

    private bool IsInTwoByTwoImpactArea(Vector2Int tileLocation)
    {
        int dx = tileLocation.x - impactGridLocation.x;
        int dy = tileLocation.y - impactGridLocation.y;
        return dx >= 0 && dx <= 1 && dy >= 0 && dy <= 1;
    }

    private void SpawnImpactParticles()
    {
        if (isBombardProjectile && isFlamingAndSmoking)
        {
            SpawnBombardSmokePuff();
        }

        if (impactParticlesPrefab != null)
        {
            ParticleSystem instance = Instantiate(impactParticlesPrefab, impactWorldPosition, Quaternion.identity);
            instance.Play();
            return;
        }

        if (!isBombardProjectile || !isFlamingAndSmoking)
        {
            return;
        }

        GameObject fxObj = new GameObject("BombardImpactParticles");
        fxObj.transform.position = impactWorldPosition;

        ParticleSystem ps = fxObj.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystemRenderer psRenderer = fxObj.GetComponent<ParticleSystemRenderer>();
        if (psRenderer != null)
        {
            if (cachedImpactParticleMaterial == null)
            {
                Shader spriteShader = Shader.Find("Sprites/Default");
                if (spriteShader != null)
                {
                    cachedImpactParticleMaterial = new Material(spriteShader);
                }
            }
            if (cachedImpactParticleMaterial != null)
            {
                psRenderer.sharedMaterial = cachedImpactParticleMaterial;
            }
            psRenderer.sortingOrder = 20;
        }

        var main = ps.main;
        main.duration = 0.45f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 3.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.28f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.55f, 0.42f, 0.28f, 1f),
            new Color(0.95f, 0.65f, 0.25f, 1f));
        main.gravityModifier = 0.8f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.stopAction = ParticleSystemStopAction.Destroy;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 24) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 0.35f;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        if (cachedImpactSizeCurve == null)
        {
            cachedImpactSizeCurve = new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(1f, 0f));
        }
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, cachedImpactSizeCurve);

        ps.Play();
    }

    private void SpawnBombardSmokePuff()
    {
        GameObject smokeObj = new GameObject("BombardSmokePuff");
        smokeObj.transform.position = impactWorldPosition;

        ParticleSystem ps = smokeObj.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystemRenderer psRenderer = smokeObj.GetComponent<ParticleSystemRenderer>();
        if (psRenderer != null)
        {
            psRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            psRenderer.sharedMaterial = GetOrCreateSmokeMaterial();
            psRenderer.sortingLayerName = "Wall";
            psRenderer.sortingOrder = 55;
        }

        var main = ps.main;
        main.duration = 1.6f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.55f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 1.15f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.55f, 1.15f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.24f, 0.22f, 0.21f, 0.78f),
            new Color(0.46f, 0.43f, 0.40f, 0.90f));
        main.gravityModifier = -0.08f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.stopAction = ParticleSystemStopAction.Destroy;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 16) });

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 0.45f;

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-0.65f, 0.65f);
        vel.y = new ParticleSystem.MinMaxCurve(0.75f, 1.55f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        if (cachedSmokeSizeCurve == null)
        {
            cachedSmokeSizeCurve = new AnimationCurve(
                new Keyframe(0f, 0.55f),
                new Keyframe(0.35f, 1.15f),
                new Keyframe(1f, 1.45f));
        }
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, cachedSmokeSizeCurve);

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        if (cachedSmokeColorGradient == null)
        {
            cachedSmokeColorGradient = new Gradient();
            cachedSmokeColorGradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.8f, 0.8f, 0.8f), 1f) },
                new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.65f, 0.45f), new GradientAlphaKey(0f, 1f) });
        }
        colorOverLifetime.color = cachedSmokeColorGradient;

        ps.Play();
    }

    private static Material GetOrCreateSmokeMaterial()
    {
        if (cachedSmokeMaterial != null) return cachedSmokeMaterial;

        if (cachedSmokeTexture == null)
        {
            const int size = 12;
            cachedSmokeTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };

            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                float ny = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    float noise = Mathf.PerlinNoise(x * 0.55f + 3.1f, y * 0.55f + 8.7f);
                    float alpha = dist <= 0.95f
                        ? Mathf.Clamp01((1f - dist) * Mathf.Lerp(0.75f, 1.35f, noise))
                        : 0f;
                    cachedSmokeTexture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            cachedSmokeTexture.Apply();
        }

        Shader spriteShader = Shader.Find("Sprites/Default");
        if (spriteShader == null) spriteShader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        cachedSmokeMaterial = new Material(spriteShader) { mainTexture = cachedSmokeTexture };
        return cachedSmokeMaterial;
    }

    private void AttachFlightTrailParticles()
    {
        if (!hasFixedImpactPoint) return;

        if (!isBombardProjectile)
        {
            if (arrowTrailRenderer == null)
            {
                arrowTrailRenderer = GetComponent<TrailRenderer>();
                if (arrowTrailRenderer == null)
                {
                    arrowTrailRenderer = gameObject.AddComponent<TrailRenderer>();
                }
                arrowTrailRenderer.time = 0.14f;
                arrowTrailRenderer.startWidth = 0.055f;
                arrowTrailRenderer.endWidth = 0.0f;
                arrowTrailRenderer.minVertexDistance = 0.08f;
                arrowTrailRenderer.sortingLayerName = "Wall";
                arrowTrailRenderer.sortingOrder = 54;
                arrowTrailRenderer.sharedMaterial = GetOrCreateArrowTrailMaterial();
                if (cachedArrowTrailGradient == null)
                {
                    cachedArrowTrailGradient = new Gradient();
                    cachedArrowTrailGradient.SetKeys(
                        new[] { new GradientColorKey(new Color(0.95f, 0.98f, 1f), 0f), new GradientColorKey(new Color(0.86f, 0.92f, 1f), 1f) },
                        new[] { new GradientAlphaKey(0.65f, 0f), new GradientAlphaKey(0f, 1f) });
                }
                arrowTrailRenderer.colorGradient = cachedArrowTrailGradient;
            }

            arrowTrailRenderer.enabled = true;
            arrowTrailRenderer.Clear();
            arrowTrailRenderer.emitting = true;
            return;
        }

        if (arrowTrailRenderer != null)
        {
            arrowTrailRenderer.emitting = false;
            arrowTrailRenderer.enabled = false;
        }

        if (!isFlamingAndSmoking) return;

        trailObject = new GameObject("RoundShotTrail");
        trailObject.transform.SetParent(transform, false);
        trailObject.transform.localPosition = Vector3.zero;

        trailSystem = trailObject.AddComponent<ParticleSystem>();
        trailSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystemRenderer psRenderer = trailObject.GetComponent<ParticleSystemRenderer>();
        if (psRenderer != null)
        {
            psRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            psRenderer.sharedMaterial = GetOrCreateSmokeMaterial();
            psRenderer.sortingLayerName = "Wall";
            psRenderer.sortingOrder = 54;
        }

        var main = trailSystem.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var emission = trailSystem.emission;
        var shape = trailSystem.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;

        var col = trailSystem.colorOverLifetime;
        col.enabled = true;

        main.startLifetime = new ParticleSystem.MinMaxCurve(0.32f, 0.55f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.55f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.20f, 0.38f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.32f, 0.28f, 0.26f, 0.72f),
            new Color(0.88f, 0.48f, 0.18f, 0.78f));
        main.maxParticles = 120;

        emission.rateOverTime = 35f;
        emission.rateOverDistance = 10f;
        shape.radius = 0.08f;

        if (cachedBombardTrailGradient == null)
        {
            cachedBombardTrailGradient = new Gradient();
            cachedBombardTrailGradient.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.75f, 0.45f), 0f), new GradientColorKey(new Color(0.35f, 0.33f, 0.32f), 0.35f), new GradientColorKey(new Color(0.25f, 0.25f, 0.25f), 1f) },
                new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.55f, 0.4f), new GradientAlphaKey(0f, 1f) });
        }
        col.color = cachedBombardTrailGradient;

        trailSystem.Play();
    }

    private void ReleaseFlightTrailParticles()
    {
        if (arrowTrailRenderer != null)
        {
            arrowTrailRenderer.emitting = false;
        }

        if (trailObject == null || trailSystem == null) return;

        trailObject.transform.SetParent(null, true);
        var emission = trailSystem.emission;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 0f;
        trailSystem.Stop(false, ParticleSystemStopBehavior.StopEmitting);

        float lingerDuration = isBombardProjectile ? 0.65f : 0.25f;
        Destroy(trailObject, lingerDuration);
        trailObject = null;
        trailSystem = null;
    }

    private static Material GetOrCreateArrowTrailMaterial()
    {
        if (cachedArrowTrailMaterial != null) return cachedArrowTrailMaterial;

        if (cachedArrowTrailTexture == null)
        {
            cachedArrowTrailTexture = new Texture2D(4, 4, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 4; x++)
                {
                    float dx = Mathf.Abs(x - 1.5f);
                    float dy = Mathf.Abs(y - 1.5f);
                    float alpha = (dx + dy <= 2.0f) ? 1f : 0f;
                    cachedArrowTrailTexture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            cachedArrowTrailTexture.Apply();
        }

        Shader spriteShader = Shader.Find("Sprites/Default");
        if (spriteShader == null) spriteShader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        cachedArrowTrailMaterial = new Material(spriteShader) { mainTexture = cachedArrowTrailTexture };
        return cachedArrowTrailMaterial;
    }

    private static Sprite GetOrCreateCannonballSprite()
    {
        if (cachedCannonballSprite != null) return cachedCannonballSprite;

        const int size = 10;
        if (cachedCannonballTexture == null)
        {
            cachedCannonballTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };

            float center = (size - 1) * 0.5f;
            float radius = size * 0.44f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - center;
                    float dy = y - center;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist <= radius)
                    {
                        // Iron sphere with top-left specular highlight
                        float shade = Mathf.Clamp01(1f - (dist / radius) * 0.45f);
                        bool highlight = dx < -0.5f && dy > 0.5f && dist < radius * 0.65f;
                        Color col = highlight
                            ? new Color(0.62f, 0.64f, 0.68f, 1f)
                            : new Color(0.16f * shade, 0.17f * shade, 0.19f * shade, 1f);
                        cachedCannonballTexture.SetPixel(x, y, col);
                    }
                    else
                    {
                        cachedCannonballTexture.SetPixel(x, y, Color.clear);
                    }
                }
            }
            cachedCannonballTexture.Apply();
        }

        cachedCannonballSprite = Sprite.Create(
            cachedCannonballTexture,
            new Rect(0, 0, size, size),
            new Vector2(0.5f, 0.5f),
            32f);
        return cachedCannonballSprite;
    }

    private void DestroyWallsAndGatesInBlast()
    {
        if (!isBombardProjectile || MapManager.i == null)
        {
            return;
        }

        int blastRadius = Mathf.Max(1, splashRadius);
        if (cachedCityGenerator == null)
        {
            cachedCityGenerator = FindAnyObjectByType<ProceduralCityGenerator>();
        }
        ProceduralCityGenerator cityGenerator = cachedCityGenerator;
        bool anyDestroyed = false;

        for (int dx = -blastRadius; dx <= blastRadius; dx++)
        {
            for (int dy = -blastRadius; dy <= blastRadius; dy++)
            {
                Vector2Int pos = new Vector2Int(impactGridLocation.x + dx, impactGridLocation.y + dy);
                if (!MapManager.i.TryGetOverlayTile(pos, out OverlayTile tile) || tile == null)
                {
                    continue;
                }

                if (tile.cityCellType != ProceduralCityGenerator.CellType.Wall
                    && tile.cityCellType != ProceduralCityGenerator.CellType.Gate)
                {
                    continue;
                }

                if (!tile.TakeWallDamage(Mathf.Max(1, damage)))
                {
                    continue;
                }

                bool wasGate = tile.cityCellType == ProceduralCityGenerator.CellType.Gate;
                StructurePlacer.i?.ClearStructureTilesAt(pos);
                StructurePlacer.i?.SetWalkableGrassAt(pos);
                tile.isBlocked = false;
                tile.blocksLineOfSight = false;
                tile.cityCellType = wasGate
                    ? ProceduralCityGenerator.CellType.Road
                    : ProceduralCityGenerator.CellType.Empty;
                cityGenerator?.ClearCityWallOrGateCell(pos);
                PlaceCraterAt(pos);
                anyDestroyed = true;
            }
        }

        if (anyDestroyed)
        {
            MapManager.i?.RebuildAccessibilityRegions();
            BattlefieldMudManager.GetOrCreate()?.RecordConflictAt(impactGridLocation, 2);
        }
    }

    private void PlaceCraterAt(Vector2Int pos)
    {
        if (MapManager.i == null)
        {
            return;
        }

        if (StructurePlacer.i != null)
        {
            StructureData resolvedStructure = ResolveCraterStructure(StructurePlacer.i);
            if (resolvedStructure != null)
            {
                StructurePlacer.i.PlaceStructure(
                    resolvedStructure,
                    new Vector3Int(pos.x, pos.y, 0),
                    false,
                    false);
                if (IsOpenFieldTile(pos))
                {
                    BattlefieldMudManager.GetOrCreate()?.ApplyMudAroundCrater(pos);
                }
                return;
            }
        }

        if (craterTile != null)
        {
            MapManager.i.SetGroundTile(pos, craterTile);
        }
    }

    private void PlaceCraterTile()
    {
        if (!isBombardProjectile || MapManager.i == null)
        {
            return;
        }

        if (!IsOpenFieldTile(impactGridLocation))
        {
            return;
        }

        if (StructurePlacer.i != null)
        {
            StructureData resolvedStructure = ResolveCraterStructure(StructurePlacer.i);
            if (resolvedStructure != null)
            {
                StructurePlacer.i.PlaceStructure(
                    resolvedStructure,
                    new Vector3Int(impactGridLocation.x, impactGridLocation.y, 0),
                    false,
                    false);
                BattlefieldMudManager mudManager = BattlefieldMudManager.GetOrCreate();
                mudManager?.ApplyMudAroundCrater(impactGridLocation);
                mudManager?.RecordConflictAt(impactGridLocation, 2);
                return;
            }
        }

        if (craterTile != null)
        {
            MapManager.i.SetGroundTile(impactGridLocation, craterTile);
            BattlefieldMudManager mudManager = BattlefieldMudManager.GetOrCreate();
            mudManager?.ApplyMudAroundCrater(impactGridLocation);
            mudManager?.RecordConflictAt(impactGridLocation, 2);
        }
    }

    private static bool IsOpenFieldTile(Vector2Int gridLocation)
    {
        return BattlefieldMudManager.IsOpenFieldTile(gridLocation);
    }

    private StructureData ResolveCraterStructure(StructurePlacer placer)
    {
        if (craterStructure != null)
        {
            return craterStructure;
        }

        if (!attemptedResourceCraterLoad)
        {
            attemptedResourceCraterLoad = true;
            cachedResourceCraterStructure = Resources.Load<StructureData>("StructureData/CraterHole_Data");
        }

        if (cachedResourceCraterStructure != null)
        {
            return cachedResourceCraterStructure;
        }

        return GetOrCreateProceduralCraterStructure(placer);
    }

    private static StructureData GetOrCreateProceduralCraterStructure(StructurePlacer placer)
    {
        int targetLayerIndex = ResolveCraterLayerIndex(placer);

        if (cachedProceduralCraterStructure != null
            && cachedProceduralCraterStructure.layers != null
            && cachedProceduralCraterStructure.layers.Count > targetLayerIndex)
        {
            return cachedProceduralCraterStructure;
        }

        if (cachedCraterSprite == null)
        {
            cachedCraterSprite = CreateProceduralCraterSprite();
        }

        StructureData data = ScriptableObject.CreateInstance<StructureData>();
        data.name = "ProceduralCraterHole_1x1";
        data.footprint = new Vector2(1, 1);
        data.tilePalette = new List<Sprite> { cachedCraterSprite };
        data.icon = cachedCraterSprite;
        data.layers = new List<LayerData>();

        for (int i = 0; i <= targetLayerIndex; i++)
        {
            data.layers.Add(new LayerData
            {
                columns = new List<ColumnData>
                {
                    new ColumnData
                    {
                        rows = new List<int> { i == targetLayerIndex ? 0 : -1 }
                    }
                }
            });
        }

        cachedProceduralCraterStructure = data;
        return cachedProceduralCraterStructure;
    }

    private static int ResolveCraterLayerIndex(StructurePlacer placer)
    {
        if (placer == null || placer.targetTilemaps == null || placer.targetTilemaps.Count == 0)
        {
            return 0;
        }

        for (int i = 0; i < placer.targetTilemaps.Count; i++)
        {
            Tilemap tm = placer.targetTilemaps[i];
            if (tm != null && tm.gameObject.name.IndexOf("FloorDecal", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return i;
            }
        }

        for (int i = 0; i < placer.targetTilemaps.Count; i++)
        {
            Tilemap tm = placer.targetTilemaps[i];
            if (tm != null && tm.gameObject.name.IndexOf("Floor", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return i;
            }
        }

        if (placer.targetTilemaps.Count > 5) return 5;
        if (placer.targetTilemaps.Count > 4) return 4;
        return 0;
    }

    private static Sprite CreateProceduralCraterSprite()
    {
        const int width = 32;
        const int height = 16;

        if (cachedCraterTexture == null)
        {
            cachedCraterTexture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };

            float halfW = (width - 1) * 0.5f;
            float halfH = (height - 1) * 0.5f;
            for (int y = 0; y < height; y++)
            {
                float ny = (y - halfH) / (halfH * 0.72f);
                for (int x = 0; x < width; x++)
                {
                    float nx = (x - halfW) / (halfW * 0.72f);
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    float noise = (Mathf.PerlinNoise(x * 0.55f + 13.1f, y * 0.55f + 7.4f) - 0.5f) * 0.22f;
                    float r = dist + noise;

                    if (r <= 0.52f)
                    {
                        // Deep dark crater center
                        Color pit = Color.Lerp(new Color(0.06f, 0.05f, 0.04f, 0.96f), new Color(0.14f, 0.10f, 0.08f, 0.94f), r / 0.52f);
                        cachedCraterTexture.SetPixel(x, y, pit);
                    }
                    else if (r <= 0.84f)
                    {
                        // Scorched earth rim with slight isometric lip shading
                        float lipShade = (ny < 0f) ? 1.15f : 0.85f;
                        Color rim = new Color(0.24f * lipShade, 0.18f * lipShade, 0.13f * lipShade, 0.88f);
                        cachedCraterTexture.SetPixel(x, y, rim);
                    }
                    else if (r <= 1.02f)
                    {
                        // Scattered soot edge
                        float alpha = Mathf.Clamp01((1.02f - r) / 0.18f) * 0.55f;
                        cachedCraterTexture.SetPixel(x, y, new Color(0.16f, 0.13f, 0.10f, alpha));
                    }
                    else
                    {
                        cachedCraterTexture.SetPixel(x, y, Color.clear);
                    }
                }
            }

            cachedCraterTexture.Apply();
        }

        return Sprite.Create(cachedCraterTexture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 32f);
    }
}
