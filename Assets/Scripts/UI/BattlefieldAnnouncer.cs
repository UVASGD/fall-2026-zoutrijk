using System;
using System.Collections;
using TMPro;
using UnityEngine;

/// <summary>
/// Handles text popups in the top left of the screen during battle, notifying the player about events transpiring.
/// Similar logic may be used for the general speech text popup
/// </summary>
public class BattlefieldAnnouncer : MonoBehaviour
{
    public static BattlefieldAnnouncer i;
    public static BattlefieldAnnouncer generalSpeechBubble; //I call this a doubleton (crap architecture but terse coding)
    public static BattlefieldAnnouncer enemyGeneralSpeechBubble;
    [SerializeField] bool cornerAnnouncer = false; //whether or not this is the main UI announcer in the corner (general's speeches use a separate one)
    [SerializeField] bool isGeneralSpeechBubble = false;
    [SerializeField] Vector3 speechBubbleOffset = new Vector3(0f, 1.25f, 0f);
    public event Action<string> onBattleFieldMessage;
    [SerializeField] Transform textParent; //should have a horizontal layout group for the text objects
    [SerializeField] GameObject textPrefab; //white announcement text for whatever message, must have a TMPro text comp

    private float textLagTime = 2f; //time where the text is fully visible before fading away
    private float textFadeawayTime = 1f; //time where the text fades away
    private Transform followTarget;
    private Canvas parentCanvas;

    void Awake()
    {
        if(i==null && cornerAnnouncer) i = this;
        else if(isGeneralSpeechBubble && generalSpeechBubble == null) generalSpeechBubble = this;
        parentCanvas = GetComponentInParent<Canvas>();
        if (isGeneralSpeechBubble)
        {
            transform.SetAsLastSibling();
        }
    }

    void OnDestroy()
    {
        if (i == this) i = null;
        if (generalSpeechBubble == this) generalSpeechBubble = null;
        if (enemyGeneralSpeechBubble == this) enemyGeneralSpeechBubble = null;
    }

    /// <summary>
    /// Returns a dedicated speech bubble for the enemy general, cloning the player speech bubble if needed.
    /// </summary>
    public static BattlefieldAnnouncer GetOrCreateEnemySpeechBubble()
    {
        if (enemyGeneralSpeechBubble != null)
        {
            return enemyGeneralSpeechBubble;
        }

        if (generalSpeechBubble == null)
        {
            return null;
        }

        GameObject clone = Instantiate(generalSpeechBubble.gameObject, generalSpeechBubble.transform.parent);
        clone.name = "EnemyGeneralSpeechBubble";
        enemyGeneralSpeechBubble = clone.GetComponent<BattlefieldAnnouncer>();
        if (enemyGeneralSpeechBubble != null)
        {
            enemyGeneralSpeechBubble.cornerAnnouncer = false;
            enemyGeneralSpeechBubble.isGeneralSpeechBubble = true;
            if (enemyGeneralSpeechBubble.textParent != null)
            {
                for (int idx = enemyGeneralSpeechBubble.textParent.childCount - 1; idx >= 0; idx--)
                {
                    Destroy(enemyGeneralSpeechBubble.textParent.GetChild(idx).gameObject);
                }
            }
            enemyGeneralSpeechBubble.transform.SetAsLastSibling();
        }
        return enemyGeneralSpeechBubble;
    }

    void LateUpdate()
    {
        if (!isGeneralSpeechBubble || followTarget == null) return;

        if (parentCanvas != null && parentCanvas.renderMode != RenderMode.WorldSpace)
        {
            Camera cam = Camera.main;
            if (cam != null)
            {
                Vector3 screenPos = cam.WorldToScreenPoint(followTarget.position + speechBubbleOffset);
                transform.position = screenPos;
            }
        }
    }

    void OnEnable()
    {
        onBattleFieldMessage += AnnounceBattlefieldMessage;
    }

    void OnDisable()
    {
        onBattleFieldMessage -= AnnounceBattlefieldMessage;
    }

    private void AnnounceBattlefieldMessage(string message)
    {
        if (isGeneralSpeechBubble)
        {
            transform.SetAsLastSibling();
        }

        TMP_Text newText = Instantiate(textPrefab, textParent).GetComponent<TMP_Text>();

        newText.text = message;
        
        StartCoroutine(StartTextPopupCountdown(newText));
    }

    private IEnumerator StartTextPopupCountdown(TMP_Text tmpText)
    {
        yield return new WaitForSeconds(textLagTime);
        float elapsedTime = 0f;
        float percentage;
        while(elapsedTime < textFadeawayTime)
        {
            elapsedTime += Time.deltaTime;
            percentage = elapsedTime / textFadeawayTime;
            tmpText.alpha = 1 - percentage; //so it disappears linearly

            yield return null;
        }
    

        Destroy(tmpText.gameObject); //finally destroy once the fadeout is complete    
        yield return null;
    }

    public void TestBattlefieldAnnouncement()
    {
        onBattleFieldMessage?.Invoke("This is a test announcement");
    }

    public void BattlefieldAnnouncement(string announcement)
    {
        onBattleFieldMessage?.Invoke(announcement);
    }

    /// <summary>
    /// Attaches this speech bubble to hover over a speaking unit's transform.
    /// </summary>
    public void AttachToSpeaker(Transform speakerTransform)
    {
        followTarget = speakerTransform;
        if (isGeneralSpeechBubble)
        {
            transform.SetAsLastSibling();
        }
        if (speakerTransform == null) return;

        if (parentCanvas == null) parentCanvas = GetComponentInParent<Canvas>();
        if (parentCanvas == null || parentCanvas.renderMode == RenderMode.WorldSpace)
        {
            transform.SetParent(speakerTransform, false);
            transform.localPosition = speechBubbleOffset;
        }
        else if (Camera.main != null)
        {
            Vector3 screenPos = Camera.main.WorldToScreenPoint(speakerTransform.position + speechBubbleOffset);
            transform.position = screenPos;
        }
    }
}