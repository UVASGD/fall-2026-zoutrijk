using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

public class TitleScreen : MonoBehaviour
{
    [SerializeField] GameObject credits;
    [SerializeField] private AudioClip mainMenuTheme;
    [SerializeField] string SGDWebsiteUrl = "https://uvasgd.itch.io/";
    [SerializeField] TMP_Text buildversionText;
    private AudioSource fallbackMusicSource;

    private void Start()
    {
        if(buildversionText != null)
        {
            buildversionText.text = Application.version;
        }

        if (mainMenuTheme == null)
        {
            return;
        }

        if (AudioManager.Instance != null)
        {
            AudioManager.Instance.PlayMusic(mainMenuTheme);
            return;
        }

        fallbackMusicSource = GetComponent<AudioSource>();
        if (fallbackMusicSource == null)
        {
            fallbackMusicSource = gameObject.AddComponent<AudioSource>();
        }
        fallbackMusicSource.clip = mainMenuTheme;
        fallbackMusicSource.loop = true;
        fallbackMusicSource.playOnAwake = false;
        fallbackMusicSource.Play();
    }

    public void StartGame()
    {
        SceneManager.LoadScene("TestCampaign");
    }

    public void CloseGame()
    {
        Application.Quit();
    }

    bool creditsShown = false;
    public void ShowCredits()
    {
        creditsShown = !creditsShown;
        credits.gameObject.SetActive(creditsShown);
    }

    public void OpenSGDWebsite()
    {
        Application.OpenURL(SGDWebsiteUrl);
    }
}
