using UnityEngine;
using UnityEngine.Tilemaps;

[CreateAssetMenu(fileName = "New Projectile", menuName = "Weapons/New Projectile")]
public class Projectile : ScriptableObject
{
    [SerializeField] private Sprite sprite;
    [SerializeField] private int damage;
    [SerializeField] private int splashRadius;
    [Header("Impact Crater")]
    [SerializeField] private bool leaveCraterOnImpact;
    [SerializeField] private bool flamingAndSmoking = true;
    [SerializeField] private TileBase craterTile;
    [SerializeField] private StructureData craterStructure;
    [SerializeField] private ParticleSystem impactParticlesPrefab;

    [Header("Camera Shake")]
    [SerializeField] private bool causeScreenShakeOnFire;
    [SerializeField] [Min(0f)] private float fireShakeIntensity = 0.85f;
    [SerializeField] [Min(0f)] private float fireShakeDuration = 0.5f;
    [SerializeField] [Min(1f)] private float fireShakeMaxDistance = 26f;

    public Sprite Sprite => sprite;
    public int Damage => damage;
    public int SplashRadius => Mathf.Max(0, splashRadius);
    public bool LeaveCraterOnImpact => leaveCraterOnImpact;
    public bool FlamingAndSmoking => flamingAndSmoking;
    public TileBase CraterTile => craterTile;
    public StructureData CraterStructure => craterStructure;
    public ParticleSystem ImpactParticlesPrefab => impactParticlesPrefab;
    public bool CauseScreenShakeOnFire => causeScreenShakeOnFire;
    public float FireShakeIntensity => fireShakeIntensity;
    public float FireShakeDuration => fireShakeDuration;
    public float FireShakeMaxDistance => fireShakeMaxDistance;
}
