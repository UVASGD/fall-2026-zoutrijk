using System;
using UnityEngine;

public class CombatMusicManager : MonoBehaviour
{
    public static CombatMusicManager i;
    public static event Action onFirstMeleeDamage;

    void Awake()
    {
        if (i == null) i = this;
    }

    [SerializeField] AudioClip deploymentTheme;
    [SerializeField] AudioClip preClash;
    [SerializeField] AudioClip meleeClashTheme;

    private bool hasTriggeredMeleeClash;

    /// <summary>
    /// Plays the deployment theme
    /// </summary>
    public void PlayDeploymentTheme()
    {
        hasTriggeredMeleeClash = false;
        AudioManager.Instance?.PlayMusic(deploymentTheme);
    }

    public void PlayTacticalTheme()
    {
        hasTriggeredMeleeClash = false;
        AudioManager.Instance?.PlayMusic(preClash);
    }

    /// <summary>
    /// Transitions to the melee clash theme the first time a unit takes melee damage in battle.
    /// </summary>
    public void NotifyFirstMeleeDamage()
    {
        if (hasTriggeredMeleeClash) return;

        hasTriggeredMeleeClash = true;
        onFirstMeleeDamage?.Invoke();
        AudioManager.Instance?.PlayBattleAmbience();

        if (meleeClashTheme != null)
        {
            AudioManager.Instance?.PlayMusic(meleeClashTheme);
        }
    }
}