using System.Xml.Serialization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class CampaignResultsScreen : MonoBehaviour
{
    [TextArea(3,5)] [SerializeField] string victoryText;
    [TextArea(3,5)] [SerializeField] string defeatText;

    [SerializeField] GameObject graphicsParent;
    [SerializeField] TMP_Text headerText; //either victory or defeat
    [SerializeField] TMP_Text bodyText;
    [SerializeField] Image resultImage; //may not end up being implemented

    public void CampaignVictory()
    {
        headerText.text = "Glory!";
        bodyText.text = victoryText;
        graphicsParent.gameObject.SetActive(true);
    }

    public void CampaignDefeat()
    {
        headerText.text = "Catastrophe!";
        bodyText.text = defeatText;
        graphicsParent.gameObject.SetActive(true);
    }

    public void CloseGame()
    {
        Application.Quit();
    }
}
