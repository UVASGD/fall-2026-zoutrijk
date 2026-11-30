using System;
using System.IO;
using UnityEngine;

/// <summary>
/// Persists and loads CampaignStateCapture snapshots as JSON under Application.persistentDataPath/Saves.
/// </summary>
public static class CampaignSaveSystem
{
    private const string SaveFolderName = "Saves";
    public const string AutosaveSlot = "autosave";

    public static string GetSaveDirectory()
    {
        return Path.Combine(Application.persistentDataPath, SaveFolderName);
    }

    public static string GetSavePath(string slotName = AutosaveSlot)
    {
        string safeSlot = string.IsNullOrWhiteSpace(slotName) ? AutosaveSlot : slotName.Trim();
        return Path.Combine(GetSaveDirectory(), $"{safeSlot}.json");
    }

    public static bool SaveToFile(CampaignStateCapture state, string slotName = AutosaveSlot)
    {
        if (state == null)
        {
            Debug.LogError("Cannot save null CampaignStateCapture.");
            return false;
        }

        try
        {
            string directory = GetSaveDirectory();
            if (!Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonUtility.ToJson(state, true);
            File.WriteAllText(GetSavePath(slotName), json);
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to save campaign to slot '{slotName}': {ex.Message}");
            return false;
        }
    }

    public static bool TryLoadFromFile(string slotName, out CampaignStateCapture state)
    {
        state = null;
        string path = GetSavePath(slotName);
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            string json = File.ReadAllText(path);
            state = JsonUtility.FromJson<CampaignStateCapture>(json);
            return state != null;
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to load campaign from slot '{slotName}': {ex.Message}");
            state = null;
            return false;
        }
    }

    public static bool HasSave(string slotName = AutosaveSlot)
    {
        return File.Exists(GetSavePath(slotName));
    }

    public static void DeleteSave(string slotName = AutosaveSlot)
    {
        string path = GetSavePath(slotName);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
