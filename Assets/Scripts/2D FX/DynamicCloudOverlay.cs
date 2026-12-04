using UnityEngine;

/// <summary>
/// Renders small, drifting clouds and synchronized ground shadows across isometric battlemaps
/// using domain-warped (transformed) Perlin noise with zero per-frame texture regeneration.
/// </summary>
public class DynamicCloudOverlay : MonoBehaviour
{
    [Header("Cumulonimbus Shadow Noise")]
    [Range(32, 1024)] [SerializeField] private int textureSize = 192;
    [Tooltip("Lower values produce larger, sweeping cumulonimbus cloud shadows.")]
    [Range(0.1f, 20f)] [SerializeField] private float cloudScale = 2.0f;
    [Tooltip("Controls how sparse/spaced out the cloud shadows are across the map.")]
    [Range(0.2f, 10f)] [SerializeField] private float cloudSpacing = 1.6f;
    [Range(0f, 3f)] [SerializeField] private float domainWarpStrength = 0.28f;
    [Range(0f, 1f)] [SerializeField] private float coverageThreshold = 0.56f;
    [Range(0.001f, 0.5f)] [SerializeField] private float edgeSoftness = 0.09f;
    [Tooltip("Inverts cloud coverage (1 - alpha) to flip shaded and sunlit regions.")]
    [SerializeField] private bool oneMinus = false;
    [SerializeField] private bool pixelCrisp = true;

    [Header("Motion & Visuals")]
    [SerializeField] private Vector2 windVelocity = new Vector2(0.008f, -0.004f);
    [Tooltip("Clouds are treated as above the camera by default, casting ground shadows without a mist layer.")]
    [SerializeField] private bool renderCloudPuffs = false;
    [SerializeField] private Color cloudColor = new Color(0.98f, 0.99f, 1.0f, 0.15f);
    [SerializeField] private Color shadowColor = new Color(0.05f, 0.06f, 0.15f, 0.32f);
    [SerializeField] private Vector2 shadowOffset = new Vector2(0f, 0f);
    [SerializeField] private float cloudAltitudeOffset = 1.6f;

    [Header("Sorting")]
    [SerializeField] private string shadowSortingLayer = "FloorDecal";
    [SerializeField] private int shadowSortingOrder = 10;
    [SerializeField] private string cloudSortingLayer = "Floor Highlight";
    [SerializeField] private int cloudSortingOrder = 50;

    private Texture2D cloudTexture;
    private Material cloudMaterial;
    private Material shadowMaterial;
    private MeshRenderer cloudRenderer;
    private MeshRenderer shadowRenderer;
    private Mesh quadMesh;
    private Vector2 uvOffset;
    private bool initialized;
    private float noiseSeed;
    private Bounds lastWorldBounds;
    private bool hasWorldBounds;
    private bool pendingTextureRebuild;
    private bool pendingVisualSync;

    private void Awake()
    {
        EnsureInitialized();
    }

    private void OnValidate()
    {
        if (!Application.isPlaying || !initialized) return;
        pendingTextureRebuild = true;
        pendingVisualSync = true;
    }

    private void Update()
    {
        if (!initialized) return;

        if (pendingTextureRebuild)
        {
            pendingTextureRebuild = false;
            RebuildCloudTexture();
        }

        if (pendingVisualSync)
        {
            pendingVisualSync = false;
            ApplyVisualSettings();
        }

        uvOffset += windVelocity * Time.deltaTime;
        uvOffset.x = Mathf.Repeat(uvOffset.x, 1f);
        uvOffset.y = Mathf.Repeat(uvOffset.y, 1f);

        if (cloudMaterial != null) cloudMaterial.mainTextureOffset = uvOffset;
        if (shadowMaterial != null) shadowMaterial.mainTextureOffset = uvOffset;
    }

    private void OnDestroy()
    {
        if (cloudTexture != null) Destroy(cloudTexture);
        if (cloudMaterial != null) Destroy(cloudMaterial);
        if (shadowMaterial != null) Destroy(shadowMaterial);
        if (quadMesh != null) Destroy(quadMesh);
    }

    /// <summary>
    /// Sizes and positions the cloud & shadow overlays to cover the generated battlemap bounds.
    /// </summary>
    public void ConfigureForMapBounds(Bounds worldBounds)
    {
        EnsureInitialized();
        lastWorldBounds = worldBounds;
        hasWorldBounds = true;
        ApplyVisualSettings();
    }

    public void EnsureInitialized()
    {
        if (initialized) return;
        initialized = true;
        noiseSeed = Random.Range(0f, 500f);

        cloudTexture = BuildTransformedCloudTexture(Mathf.Clamp(textureSize, 32, 1024), noiseSeed);

        Shader shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (shader == null) shader = Shader.Find("Sprites/Default");

        cloudMaterial = new Material(shader) { mainTexture = cloudTexture, color = cloudColor };
        shadowMaterial = new Material(shader) { mainTexture = cloudTexture, color = shadowColor };

        quadMesh = CreateUnitQuadMesh();
        shadowRenderer = CreateOverlayLayer("CloudShadows", shadowMaterial, shadowSortingLayer, shadowSortingOrder);
        cloudRenderer = CreateOverlayLayer("CloudPuffs", cloudMaterial, cloudSortingLayer, cloudSortingOrder);
        if (cloudRenderer != null) cloudRenderer.enabled = renderCloudPuffs;
    }

    private void RebuildCloudTexture()
    {
        int targetSize = Mathf.Clamp(textureSize, 32, 1024);
        if (cloudTexture != null && cloudTexture.width == targetSize && cloudTexture.height == targetSize)
        {
            cloudTexture.filterMode = pixelCrisp ? FilterMode.Point : FilterMode.Bilinear;
            FillTransformedCloudTexture(cloudTexture, targetSize, noiseSeed);
        }
        else
        {
            if (cloudTexture != null) Destroy(cloudTexture);
            cloudTexture = BuildTransformedCloudTexture(targetSize, noiseSeed);
            if (cloudMaterial != null) cloudMaterial.mainTexture = cloudTexture;
            if (shadowMaterial != null) shadowMaterial.mainTexture = cloudTexture;
        }
    }

    private void ApplyVisualSettings()
    {
        if (cloudMaterial != null) cloudMaterial.color = cloudColor;
        if (shadowMaterial != null) shadowMaterial.color = shadowColor;

        Bounds bounds = hasWorldBounds
            ? lastWorldBounds
            : new Bounds(transform.position, new Vector3(64f, 64f, 1f));
        float width = Mathf.Max(32f, bounds.size.x * 1.15f);
        float height = Mathf.Max(32f, bounds.size.y * 1.15f);
        Vector3 center = bounds.center;

        if (shadowRenderer != null)
        {
            shadowRenderer.transform.position = center + new Vector3(shadowOffset.x, shadowOffset.y, 0f);
            shadowRenderer.transform.localScale = new Vector3(width, height, 1f);
            shadowRenderer.sortingLayerName = shadowSortingLayer;
            shadowRenderer.sortingOrder = shadowSortingOrder;
        }

        if (cloudRenderer != null)
        {
            cloudRenderer.enabled = renderCloudPuffs;
            cloudRenderer.transform.position = center + new Vector3(0f, cloudAltitudeOffset, 0f);
            cloudRenderer.transform.localScale = new Vector3(width, height, 1f);
            cloudRenderer.sortingLayerName = cloudSortingLayer;
            cloudRenderer.sortingOrder = cloudSortingOrder;
        }
    }

    private MeshRenderer CreateOverlayLayer(string layerName, Material mat, string sortingLayer, int sortingOrder)
    {
        Transform existing = transform.Find(layerName);
        GameObject go = existing != null ? existing.gameObject : new GameObject(layerName);
        go.transform.SetParent(transform, false);

        MeshFilter mf = go.GetComponent<MeshFilter>();
        if (mf == null) mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = quadMesh;

        MeshRenderer mr = go.GetComponent<MeshRenderer>();
        if (mr == null) mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.sortingLayerName = sortingLayer;
        mr.sortingOrder = sortingOrder;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return mr;
    }

    private Texture2D BuildTransformedCloudTexture(int size, float seed)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = pixelCrisp ? FilterMode.Point : FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Repeat
        };

        FillTransformedCloudTexture(tex, size, seed);
        return tex;
    }

    private void FillTransformedCloudTexture(Texture2D tex, int size, float seed)
    {

        Color32[] pixels = new Color32[size * size];
        float invSize = 1f / size;

        // Isometric shear + periodic trig warping for large, contiguous cumulonimbus shadow shapes
        float effectiveThreshold = Mathf.Clamp(coverageThreshold + (cloudSpacing - 1f) * 0.055f, 0.35f, 0.84f);

        for (int y = 0; y < size; y++)
        {
            float v = y * invSize;
            float ay = v * Mathf.PI * 2f;
            for (int x = 0; x < size; x++)
            {
                float u = x * invSize;
                float ax = u * Mathf.PI * 2f;

                // Seamless 2D periodic coordinates on a torus so scrolling never shows seams
                float px = Mathf.Cos(ax);
                float py = Mathf.Sin(ax);
                float pz = Mathf.Cos(ay);
                float pw = Mathf.Sin(ay);

                // Isometric shear transform
                float tx = (px + 0.45f * pz) * cloudScale;
                float ty = (py - 0.35f * pw) * cloudScale;

                float warpX = Mathf.PerlinNoise(seed + tx * 0.85f, seed + ty * 0.85f) - 0.5f;
                float warpY = Mathf.PerlinNoise(seed + 41.3f + ty * 0.85f, seed + 17.9f + tx * 0.85f) - 0.5f;

                float su = tx + warpX * domainWarpStrength * cloudScale;
                float sv = ty + warpY * domainWarpStrength * cloudScale;

                // 3-octave fBm for broad, contiguous cumulonimbus silhouettes with billowing edges
                float n1 = Mathf.PerlinNoise(seed + su, seed + sv);
                float n2 = Mathf.PerlinNoise(seed + 71.4f + su * 2.0f, seed + 43.8f + sv * 2.0f);
                float n3 = Mathf.PerlinNoise(seed + 137.2f + su * 4.0f, seed + 95.1f + sv * 4.0f);
                float density = n1 * 0.65f + n2 * 0.25f + n3 * 0.10f;

                float alpha = Mathf.SmoothStep(effectiveThreshold, effectiveThreshold + edgeSoftness, density);
                if (oneMinus) alpha = 1f - alpha;
                byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();
    }

    private static Mesh CreateUnitQuadMesh()
    {
        Mesh mesh = new Mesh { name = "CloudQuad" };
        mesh.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f),
            new Vector3(0.5f, -0.5f, 0f),
            new Vector3(0.5f, 0.5f, 0f),
            new Vector3(-0.5f, 0.5f, 0f)
        };
        mesh.uv = new[]
        {
            new Vector2(0f, 0f),
            new Vector2(1f, 0f),
            new Vector2(1f, 1f),
            new Vector2(0f, 1f)
        };
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        mesh.RecalculateBounds();
        return mesh;
    }
}
