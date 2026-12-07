using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Static class that contains various utility functions and constants for use elsewhere in this project.
/// </summary>
public static class ZUtilities
{
    #region fields
    public const float BASE_MOVEMENT_RANGE = 8f;
    public const float DISCIPLINE_MOVEMENT_RANGE_MULTIPLIER = 0.05f;
    public const float DISCIPLINE_MORALE_BONUS_PER_POINT = 0.05f;
    public const float RESPECT_ATTACK_POWER_MULTIPLIER = 0.05f;
    public const float ADMINISTRATION_TAX_INCOME_MULTIPLIER = 0.10f;
    public const float DREAD_ENEMY_MORALE_PENALTY_PER_POINT = 0.05f;
    public const int VETERANCY_MORALE_BONUS_PER_POINT = 1;
    public const float CAMPAIGN_MOVEMENT_PIXEL_CONSTANT = 64f;
    #endregion fields

    /// <summary>
    /// Destroys all children of a GameObject. Use responsibly. Cannot lead to data loss.
    /// </summary>
    /// <param name="gameObject"></param>
    public static void DestroyAllChildren(GameObject gameObject)
    {
        foreach (Transform child in gameObject.transform)
        {
            UnityEngine.Object.Destroy(child.gameObject);
        }
    }

    /// <summary>
    /// Returns a fresh copy of an object that is not tied to the original. Use when modifying ScriptableObjects that you don't want to overwrite the disc versions of.
    /// </summary>
    /// <param name="source"></param>
    /// <returns></returns>
    public static object DeepClone(object source)
    {
        if (source == null) return null;
        try
        {
            var type = source.GetType();
            string json = JsonUtility.ToJson(source);
            var clone = Activator.CreateInstance(type);
            JsonUtility.FromJsonOverwrite(json, clone);
            return clone;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Reuseable 2D lerper that attaches a coroutine to the runner monobehavior. TLDR: make sure the mono calling the coroutine does NOT get disabled until after the lerp should be done.
    /// </summary>
    /// <param name="runner"></param>
    /// <param name="toMove"></param>
    /// <param name="targetPos"></param>
    /// <param name="lerpTime"></param>
    public static void Generic2DLerp(this MonoBehaviour runner, GameObject toMove, Vector2 targetPos, float lerpTime, AnimationCurve animationCurve = null)
    {
        runner.StartCoroutine(LerpHelper(toMove, targetPos, lerpTime, animationCurve));
    }

    /// <summary>
    /// Helper function for lerper that is attached to the runner 
    /// </summary>
    /// <param name="moving"></param>
    /// <param name="lerpTime"></param>
    /// <param name="runner"></param>
    /// <returns></returns>
    private static IEnumerator LerpHelper(GameObject moving, Vector2 targetPos, float lerpTime, AnimationCurve animationCurve)
    {
        float elapsed = 0f;
        Vector2 startingPos = moving.transform.position;

        while (elapsed < lerpTime)
        {
            elapsed += Time.deltaTime;
            float percent = elapsed / lerpTime;

            if (animationCurve != null) moving.transform.position = Vector2.Lerp(startingPos, targetPos, animationCurve.Evaluate(percent));
            else moving.transform.position = Vector2.Lerp(startingPos, targetPos, percent);

            yield return null;
        }

        yield return null;
    }

    public static T GetRandomElement<T>(List<T> list)
    {
        return list[UnityEngine.Random.Range(0, list.Count)];
    }
}