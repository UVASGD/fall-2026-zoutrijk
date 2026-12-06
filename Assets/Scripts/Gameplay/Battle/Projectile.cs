using UnityEngine;
using UnityEngine.Tilemaps;

[CreateAssetMenu(fileName = "New Projectile", menuName = "Weapons/New Projectile")]
public class Projectile : ScriptableObject
{
    [SerializeField] private Sprite sprite;
    [SerializeField] private int damage;
    [SerializeField] private int splashRadius;
    [SerializeField] private TileBase craterTile;
    [SerializeField] private StructureData craterStructure;
    [SerializeField] private ParticleSystem impactParticlesPrefab;

    public Sprite Sprite => sprite;
    public int Damage => damage;
    public int SplashRadius => Mathf.Max(0, splashRadius);
    public TileBase CraterTile => craterTile;
    public StructureData CraterStructure => craterStructure;
    public ParticleSystem ImpactParticlesPrefab => impactParticlesPrefab;
}
