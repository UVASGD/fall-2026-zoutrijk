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
    private ParticleSystem impactParticlesPrefab;
    private Vector2Int impactGridLocation;
    private Vector3 impactWorldPosition;
    private bool hasFixedImpactPoint;

    public void Initialize(
        Projectile projectile,
        FieldCharacter target,
        DamageType damageType,
        bool attackerPlayerControlled,
        float travelDuration,
        float damageMultiplier = 1f)
    {
        this.target = target;
        this.damageType = damageType;
        damage = Mathf.Max(1, Mathf.RoundToInt(projectile.Damage * Mathf.Max(0.1f, damageMultiplier)));
        splashRadius = projectile.SplashRadius;
        craterTile = projectile.CraterTile;
        impactParticlesPrefab = projectile.ImpactParticlesPrefab;
        this.attackerPlayerControlled = attackerPlayerControlled;
        this.travelDuration = Mathf.Max(0.01f, travelDuration);

        ResolveImpactPoint();

        SpriteRenderer spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer == null)
        {
            spriteRenderer = gameObject.AddComponent<SpriteRenderer>();
        }

        spriteRenderer.sprite = projectile.Sprite;
        StartCoroutine(TravelToTarget());
    }

    private void ResolveImpactPoint()
    {
        if (target == null)
        {
            hasFixedImpactPoint = false;
            return;
        }

        if (target.TilePosition == null || MapManager.i == null)
        {
            impactWorldPosition = target.transform.position;
            hasFixedImpactPoint = true;
            return;
        }

        Vector2Int center = target.TilePosition.gridLocation;
        if (splashRadius <= 0)
        {
            impactGridLocation = center;
            impactWorldPosition = target.TilePosition.transform.position;
            hasFixedImpactPoint = true;
            return;
        }

        List<OverlayTile> candidates = new List<OverlayTile>();
        for (int dx = -splashRadius; dx <= splashRadius; dx++)
        {
            for (int dy = -splashRadius; dy <= splashRadius; dy++)
            {
                if (MapManager.i.TryGetOverlayTile(new Vector2Int(center.x + dx, center.y + dy), out OverlayTile tile) && tile != null)
                {
                    candidates.Add(tile);
                }
            }
        }

        OverlayTile chosenTile = candidates.Count > 0
            ? candidates[Random.Range(0, candidates.Count)]
            : target.TilePosition;

        impactGridLocation = chosenTile.gridLocation;
        impactWorldPosition = chosenTile.transform.position;
        hasFixedImpactPoint = true;
    }

    private IEnumerator TravelToTarget()
    {
        if (!hasFixedImpactPoint)
        {
            Destroy(gameObject);
            yield break;
        }

        Vector3 startPosition = transform.position;
        float elapsed = 0f;

        while (elapsed < travelDuration)
        {
            elapsed += Time.deltaTime;
            transform.position = Vector3.Lerp(
                startPosition,
                impactWorldPosition,
                Mathf.Clamp01(elapsed / travelDuration));
            yield return null;
        }

        transform.position = impactWorldPosition;
        ApplyImpactDamage();
        SpawnImpactParticles();
        PlaceCraterTile();

        Destroy(gameObject);
    }

    private void ApplyImpactDamage()
    {
        if (splashRadius <= 0)
        {
            if (target != null && target.gameObject.activeInHierarchy && !target.IsDead)
            {
                target.TakeDamage(damage, damageType);
            }
            return;
        }

        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters
            .Where(character => character != null
                && character.gameObject.activeInHierarchy
                && !character.IsDead
                && character.TilePosition != null
                && (character == target || character.PlayerControlled != attackerPlayerControlled)
                && IsInTwoByTwoImpactArea(character.TilePosition.gridLocation))
            .ToList())
        {
            character.TakeDamage(damage, damageType);
        }
    }

    private bool IsInTwoByTwoImpactArea(Vector2Int tileLocation)
    {
        int dx = tileLocation.x - impactGridLocation.x;
        int dy = tileLocation.y - impactGridLocation.y;
        return dx >= 0 && dx <= 1 && dy >= 0 && dy <= 1;
    }

    private void SpawnImpactParticles()
    {
        if (impactParticlesPrefab != null)
        {
            ParticleSystem instance = Instantiate(impactParticlesPrefab, impactWorldPosition, Quaternion.identity);
            instance.Play();
            return;
        }

        GameObject fxObj = new GameObject("BombardImpactParticles");
        fxObj.transform.position = impactWorldPosition;

        ParticleSystem ps = fxObj.AddComponent<ParticleSystem>();
        ParticleSystemRenderer psRenderer = fxObj.GetComponent<ParticleSystemRenderer>();
        if (psRenderer != null)
        {
            Shader spriteShader = Shader.Find("Sprites/Default");
            if (spriteShader != null)
            {
                psRenderer.material = new Material(spriteShader);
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
        AnimationCurve curve = new AnimationCurve(
            new Keyframe(0f, 1f),
            new Keyframe(1f, 0f));
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, curve);

        ps.Play();
    }

    private void PlaceCraterTile()
    {
        if (craterTile == null || MapManager.i == null)
        {
            return;
        }

        MapManager.i.SetGroundTile(impactGridLocation, craterTile);
    }
}
