/// <summary>
/// Context for a battle as used by SpeechSnippets to check against their list of conditions
/// </summary>
[System.Serializable]
public class BattleContext
{
    public General playerGeneral;
    public General enemyGeneral;
    public int playerArmySize;
    public int enemyArmySize;
    public float relativeStrength => enemyArmySize > 0
        ? (float)playerArmySize / enemyArmySize
        : (playerArmySize > 0 ? float.MaxValue : 1f);

    public bool playerAttacking;
    public string currentLocation;
    public bool coastalBattle; //true if there is at least one water pixel on the map
    public UnityEngine.Sprite playerFactionBanner;
    public UnityEngine.Sprite enemyFactionBanner;
    public BattleContext(General player, General enemy, int playerSize, int enemySize, bool playerAttacking)
    {
        playerGeneral = player;
        enemyGeneral = enemy;
        playerArmySize = playerSize;
        enemyArmySize = enemySize;
        this.playerAttacking = playerAttacking;
    }
}