using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.Linq;

public class AudioManager : MonoBehaviour
{
    public static AudioManager Instance;

    [SerializeField] List<AudioData> sfxList;
    [SerializeField] AudioSource sfxPlayer;
    [SerializeField] AudioSource musicPlayer;
    Dictionary<AudioId, AudioData> sfxLookup;
    AudioClip currentMusic;
    bool isMusicPaused;
    AudioSource meleePlayer;
    AudioSource speechPlayer;
    AudioSource ambiencePlayer;
    AudioSource battleAmbiencePlayer;
    Vector3? lastMeleeWorldPos;
    bool hasMeleeWorldPos;

    [Header("Spatial & Zoom Attenuation")]
    [SerializeField, Range(0.05f, 1f)] float minZoomVolume = 0.25f;
    [SerializeField, Range(0f, 1f)] float minDistanceVolume = 0.08f;
    [SerializeField] float fallbackMinCamSize = 5f;
    [SerializeField] float fallbackMaxCamSize = 25f;

    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }

        EnsureLookup();
        meleePlayer = CreateManagedAudioSource("MeleeSFXPlayer", false);
        speechPlayer = CreateManagedAudioSource("SpeechSFXPlayer", true);
        ambiencePlayer = CreateManagedAudioSource("AmbienceSFXPlayer", true);
        battleAmbiencePlayer = CreateManagedAudioSource("BattleAmbienceSFXPlayer", true);
    }

    void Start()
    {
        EnsureLookup();
    }

    void Update()
    {
        if ((meleePlayer != null && meleePlayer.isPlaying) || (battleAmbiencePlayer != null && battleAmbiencePlayer.isPlaying))
        {
            UpdateLocalizedAudioVolumes();
        }
    }

    private float BaseSfxVolume => sfxPlayer != null ? sfxPlayer.volume : 1f;

    private float GetSpatialVolumeScale(Vector3 worldPosition)
    {
        Camera cam = Camera.main;
        if (cam == null) return 1f;

        float zoomScale = GetZoomVolumeScale(cam);
        float innerRadius = Mathf.Max(2f, cam.orthographicSize * 0.75f);
        float outerRadius = Mathf.Max(innerRadius + 8f, cam.orthographicSize * 2.5f);
        float distance = Vector2.Distance(cam.transform.position, worldPosition);
        float distanceT = Mathf.InverseLerp(innerRadius, outerRadius, distance);
        float distanceScale = Mathf.Lerp(1f, minDistanceVolume, distanceT);

        return zoomScale * distanceScale;
    }

    private float GetZoomVolumeScale(Camera cam)
    {
        if (cam == null || !cam.orthographic) return 1f;

        ClickDragCam dragCam = cam.GetComponent<ClickDragCam>();
        float minSize = dragCam != null && dragCam.MaxCamSize > dragCam.MinCamSize ? dragCam.MinCamSize : fallbackMinCamSize;
        float maxSize = dragCam != null && dragCam.MaxCamSize > dragCam.MinCamSize ? dragCam.MaxCamSize : fallbackMaxCamSize;
        float zoomT = Mathf.InverseLerp(minSize, maxSize, cam.orthographicSize);
        return Mathf.Lerp(1f, minZoomVolume, zoomT);
    }

    private void UpdateLocalizedAudioVolumes()
    {
        Vector3? activeFocus = FindNearestMeleePosition() ?? lastMeleeWorldPos;
        float scale = activeFocus.HasValue
            ? GetSpatialVolumeScale(activeFocus.Value)
            : GetZoomVolumeScale(Camera.main);

        if (meleePlayer != null && meleePlayer.isPlaying)
        {
            meleePlayer.volume = BaseSfxVolume * scale;
        }

        if (battleAmbiencePlayer != null && battleAmbiencePlayer.isPlaying)
        {
            battleAmbiencePlayer.volume = BaseSfxVolume * scale;
        }
    }

    private Vector3? FindNearestMeleePosition()
    {
        Camera cam = Camera.main;
        if (cam == null || FieldCharacter.ActiveCharacters == null || FieldCharacter.ActiveCharacters.Count == 0)
        {
            return null;
        }

        Vector2 camPos = cam.transform.position;
        float bestDistSq = float.MaxValue;
        Vector3? nearest = null;

        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null || character.IsDead || character.CurrentBehavior != FieldCharacter.BehaviorState.MeleeAttacking)
            {
                continue;
            }

            float distSq = ((Vector2)character.transform.position - camPos).sqrMagnitude;
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                nearest = character.transform.position;
            }
        }

        if (nearest.HasValue)
        {
            lastMeleeWorldPos = nearest.Value;
            hasMeleeWorldPos = true;
        }

        return nearest;
    }

    private AudioSource CreateManagedAudioSource(string sourceName, bool loop)
    {
        GameObject child = new GameObject(sourceName);
        child.transform.SetParent(transform, false);
        AudioSource source = child.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = loop;
        if (sfxPlayer != null)
        {
            source.outputAudioMixerGroup = sfxPlayer.outputAudioMixerGroup;
            source.volume = sfxPlayer.volume;
        }
        return source;
    }

    private void EnsureLookup()
    {
        if (sfxLookup != null) return;
        sfxLookup = sfxList != null
            ? sfxList.GroupBy(x => x.id).ToDictionary(g => g.Key, g => g.First())
            : new Dictionary<AudioId, AudioData>();
    }

    private bool TryGetClip(AudioId audioID, out AudioClip clip)
    {
        EnsureLookup();
        if (sfxLookup.TryGetValue(audioID, out AudioData audioData) && audioData != null && audioData.clip != null)
        {
            clip = audioData.clip;
            return true;
        }

        clip = null;
        return false;
    }

    public void PlaySfx(AudioClip clip)
    {
        if (clip == null || sfxPlayer == null) return;

        sfxPlayer.PlayOneShot(clip); //Doesn't cancel other sound running async
    }

    private const float SfxMinRepeatIntervalSeconds = 0.05f;
    private readonly Dictionary<AudioClip, float> lastSfxPlayTimes = new Dictionary<AudioClip, float>();

    public void PlaySfxAt(AudioClip clip, Vector3 worldPosition)
    {
        if (clip == null || sfxPlayer == null) return;

        float now = Time.unscaledTime;
        if (lastSfxPlayTimes.TryGetValue(clip, out float lastPlayed) && (now - lastPlayed) < SfxMinRepeatIntervalSeconds)
        {
            return;
        }

        lastSfxPlayTimes[clip] = now;
        sfxPlayer.PlayOneShot(clip, GetSpatialVolumeScale(worldPosition));
    }

    public void PlaySfx(AudioId audioID)
    {
        if (!TryGetClip(audioID, out AudioClip clip)) return;

        PlaySfx(clip);
    }

    public void PlaySfxAt(AudioId audioID, Vector3 worldPosition)
    {
        if (!TryGetClip(audioID, out AudioClip clip)) return;

        PlaySfxAt(clip, worldPosition);
    }

    public void PlayMeleeSfx(AudioClip overrideClip, Vector3 worldPosition)
    {
        lastMeleeWorldPos = worldPosition;
        hasMeleeWorldPos = true;
        PlayMeleeSfx(overrideClip);
    }

    public void PlayMeleeSfx(AudioClip overrideClip = null)
    {
        if (meleePlayer == null || meleePlayer.isPlaying) return;

        AudioClip clip = overrideClip;
        if (clip == null && !TryGetClip(AudioId.meleeSounds, out clip)) return;

        meleePlayer.clip = clip;
        meleePlayer.loop = false;
        meleePlayer.volume = BaseSfxVolume * (hasMeleeWorldPos && lastMeleeWorldPos.HasValue
            ? GetSpatialVolumeScale(lastMeleeWorldPos.Value)
            : GetZoomVolumeScale(Camera.main));
        meleePlayer.Play();
    }

    public void StopMeleeSfx()
    {
        if (meleePlayer != null && meleePlayer.isPlaying)
        {
            meleePlayer.Stop();
        }
    }

    public void PlaySpeech()
    {
        if (speechPlayer == null || !TryGetClip(AudioId.generalSpeechGibberish, out AudioClip clip)) return;

        speechPlayer.clip = clip;
        speechPlayer.loop = true;
        speechPlayer.Play();
    }

    public void StopSpeech()
    {
        if (speechPlayer != null && speechPlayer.isPlaying)
        {
            speechPlayer.Stop();
        }
    }

    public void PlayAmbience(AudioId audioID)
    {
        if (ambiencePlayer == null || !TryGetClip(audioID, out AudioClip clip)) return;
        if (ambiencePlayer.isPlaying && ambiencePlayer.clip == clip) return;

        ambiencePlayer.clip = clip;
        ambiencePlayer.loop = true;
        ambiencePlayer.Play();
    }

    public void StopAmbience()
    {
        if (ambiencePlayer != null && ambiencePlayer.isPlaying)
        {
            ambiencePlayer.Stop();
        }
    }

    public void PlayBattleAmbience()
    {
        if (battleAmbiencePlayer == null || battleAmbiencePlayer.isPlaying) return;
        if (!TryGetClip(AudioId.battleAmbience, out AudioClip clip)) return;

        battleAmbiencePlayer.clip = clip;
        battleAmbiencePlayer.loop = true;
        Vector3? focus = FindNearestMeleePosition() ?? lastMeleeWorldPos;
        battleAmbiencePlayer.volume = BaseSfxVolume * (focus.HasValue
            ? GetSpatialVolumeScale(focus.Value)
            : GetZoomVolumeScale(Camera.main));
        battleAmbiencePlayer.Play();
    }

    public void StopBattleAmbience()
    {
        if (battleAmbiencePlayer != null && battleAmbiencePlayer.isPlaying)
        {
            battleAmbiencePlayer.Stop();
        }
        hasMeleeWorldPos = false;
        lastMeleeWorldPos = null;
    }

    public void StopMusic()
    {
        if (musicPlayer != null)
        {
            musicPlayer.Stop();
        }

        currentMusic = null;
        isMusicPaused = false;
    }

    public void PauseMusic()
    {
        if (musicPlayer != null && musicPlayer.isPlaying)
        {
            musicPlayer.Pause();
            isMusicPaused = true;
        }
    }

    public void ResumeMusic()
    {
        if (musicPlayer != null && isMusicPaused && currentMusic != null && !musicPlayer.isPlaying)
        {
            musicPlayer.UnPause();
            isMusicPaused = false;
        }
    }

    public void PlayMusic(AudioClip clip, bool loop = true) //this music player function originally had support for fadein, but that required the DG.Tweening library which this project does not currently utilize.
    {
        if (clip == null || clip == currentMusic) return;

        currentMusic = clip;
        isMusicPaused = false;

        musicPlayer.clip = clip;
        musicPlayer.loop = loop;

        musicPlayer.Play();
    }
}

public enum AudioId
{
    //put audioIDs here
    testBlip,
    swordClash,
    combatYell,
    clickError,
    swordfight,
    spearfight,
    summerIncidental,
    winterIncidental,
    commandSound,
    battleWon,
    battleLost,
    battleOptionScreenOpen,
    battleOptionScreenClose,
    generalSpeechGibberish,
    armiesMeet,
    battleAmbience,
    buttonClick,
    endTurn,
    hover,
    meleeSounds,
    tacticalTransition,
    burning,
    arrowFire,
    catapultLaunch
}

[System.Serializable]
public class AudioData
{
    public AudioId id;
    public AudioClip clip;
}