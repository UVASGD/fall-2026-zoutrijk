using UnityEngine;
using UnityEngine.SceneManagement;

public class TitleScreen : MonoBehaviour
{
    [SerializeField] GameObject credits;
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
}
