using System.Collections;
using UnityEngine;

/// <summary>
/// Important camera effect functions are contained, such as lerping, timed zooming, etc. Should be useable in both the campaign and battle cameras.
/// </summary>
public class CameraEffects : MonoBehaviour
{
    public static CameraEffects i;

    [SerializeField] AnimationCurve zoomTimingCurve; //used to make the zoom look cool
    [SerializeField] Camera camera;

    private float shakeIntensity;
    private float shakeDuration;
    private float shakeTimeRemaining;
    private Vector3 appliedShakeOffset;
    private float shakeSeed;

    private void Awake()
    {
        if (i == null) i = this;
        if (camera == null) camera = GetComponent<Camera>();
        shakeSeed = Random.Range(0f, 100f);
    }

    private void OnDestroy()
    {
        if (i == this) i = null;
    }

    private void LateUpdate()
    {
        if (appliedShakeOffset != Vector3.zero)
        {
            transform.position -= appliedShakeOffset;
            appliedShakeOffset = Vector3.zero;
        }

        if (shakeTimeRemaining <= 0f)
        {
            return;
        }

        shakeTimeRemaining = Mathf.Max(0f, shakeTimeRemaining - Time.unscaledDeltaTime);
        float progress = shakeDuration > 0f ? shakeTimeRemaining / shakeDuration : 0f;
        float envelope = progress * progress;
        float currentMagnitude = shakeIntensity * envelope;

        float t = Time.unscaledTime * 42f;
        float nx = (Mathf.PerlinNoise(shakeSeed, t) * 2f - 1f) * 0.65f + Random.Range(-0.35f, 0.35f);
        float ny = (Mathf.PerlinNoise(shakeSeed + 31.7f, t) * 2f - 1f) * 0.65f + Random.Range(-0.35f, 0.35f);

        appliedShakeOffset = new Vector3(nx, ny, 0f) * currentMagnitude;
        transform.position += appliedShakeOffset;
    }

    /// <summary>
    /// Triggers a camera shake scaled by proximity to a world position (e.g., firing bombards).
    /// </summary>
    public static void ShakeNear(Vector3 sourceWorldPos, float maxIntensity = 0.85f, float duration = 0.5f, float maxDistance = 26f)
    {
        CameraEffects instance = i != null ? i : FindAnyObjectByType<CameraEffects>();
        if (instance == null)
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                ClickDragCam clickCam = FindAnyObjectByType<ClickDragCam>();
                if (clickCam != null) cam = clickCam.GetComponent<Camera>();
            }
            if (cam == null) return;
            instance = cam.gameObject.AddComponent<CameraEffects>();
        }

        instance.TriggerShakeNear(sourceWorldPos, maxIntensity, duration, maxDistance);
    }

    public void TriggerShakeNear(Vector3 sourceWorldPos, float maxIntensity = 0.85f, float duration = 0.5f, float maxDistance = 26f)
    {
        if (camera == null) camera = GetComponent<Camera>();
        float effectiveMaxDistance = camera != null && camera.orthographic
            ? Mathf.Max(maxDistance, camera.orthographicSize * 2.2f)
            : maxDistance;

        float dist = Vector2.Distance(transform.position, sourceWorldPos);
        if (dist >= effectiveMaxDistance)
        {
            return;
        }

        float proximity = 1f - Mathf.Clamp01(dist / effectiveMaxDistance);
        float scaledIntensity = maxIntensity * Mathf.Pow(proximity, 1.25f);
        if (scaledIntensity <= 0.01f)
        {
            return;
        }

        shakeIntensity = Mathf.Min(1.35f, shakeIntensity * (shakeTimeRemaining > 0f ? 0.55f : 0f) + scaledIntensity);
        shakeDuration = Mathf.Max(shakeDuration, duration);
        shakeTimeRemaining = Mathf.Max(shakeTimeRemaining, duration);
    }
    /// <summary>
    /// Smoothly interpolates the camera to another position
    /// </summary>
    /// <param name="targetPos"></param>
    public void LerpCamera(Vector2 targetPos, float lerpTime)
    {
        ZUtilities.Generic2DLerp(this, gameObject, targetPos, lerpTime, zoomTimingCurve); //using ZUtilities generic lerper, of course
    }

    /// <summary>
    /// Instantly snaps the camera to a target position
    /// </summary>
    /// <param name="targetPos"></param>
    public void FocusCamera(Vector2 targetPos)
    {
        this.transform.position = targetPos;
    }

    /// <summary>
    /// Zooms the camera in to a specified position
    /// </summary>
    /// <param name="targetSize"></param>
    /// <param name="useZoomCurve"></param>
    public IEnumerator ZoomCamera(float targetSize, float lerpTime, bool useZoomCurve = true)
    {
        //linearly interpolate the size of the camera until it is the target size.
        float elapsed = 0f;
        float startingSize = camera.orthographicSize;

        while(elapsed <= lerpTime)
        {
            elapsed += Time.deltaTime;
            float percent = elapsed/lerpTime;
            //if statement for if useZoomCurve is relevant
            if (useZoomCurve)
                camera.orthographicSize = Mathf.Lerp(startingSize, targetSize, zoomTimingCurve.Evaluate(percent));
            else
                camera.orthographicSize = Mathf.Lerp(startingSize, targetSize, percent);

            yield return null;
        }

        yield break; //break just in case
    }
}