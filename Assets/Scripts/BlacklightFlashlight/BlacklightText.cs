using TMPro;
using UnityEngine;

[RequireComponent(typeof(TMP_Text))]
public class BlacklightText : MonoBehaviour
{
    [SerializeField] private Color textColor = new Color(0.7f, 0.4f, 1f, 1f);
    [SerializeField] private bool revealPerLetter = true;    // false = the whole text fades in and out together
    [SerializeField] private float fadeSpeed = 12f;          // how fast letters fade in/out

    private TMP_Text tmp;
    private float[] alphas = new float[0];
    private bool anyVisible;
    private bool needsRefresh = true;                        // true = apply the hidden state on the next frame
    private string lastText;

    static readonly int PosID      = Shader.PropertyToID("_BlacklightPos");
    static readonly int DirID      = Shader.PropertyToID("_BlacklightDir");
    static readonly int CosOuterID = Shader.PropertyToID("_BlacklightCosOuter");
    static readonly int CosInnerID = Shader.PropertyToID("_BlacklightCosInner");
    static readonly int RangeID    = Shader.PropertyToID("_BlacklightRange");
    static readonly int OnID       = Shader.PropertyToID("_BlacklightOn");

    void Awake()
    {
        tmp = GetComponent<TMP_Text>();
    }

    void OnEnable()
    {
        HideNow();
    }

    // Hides all letters immediately (also callable from other scripts)
    public void HideNow()
    {
        alphas = new float[0];       // all letters start at alpha 0
        anyVisible = false;
        needsRefresh = true;         // LateUpdate applies the hidden state
    }

    // Same math as the Shader Graph mask
    float MaskAt(Vector3 worldPos)
    {
        float on = Shader.GetGlobalFloat(OnID);
        if (on < 0.5f) return 0f;

        Vector3 lightPos = Shader.GetGlobalVector(PosID);
        Vector3 lightDir = ((Vector3)Shader.GetGlobalVector(DirID)).normalized;
        float cosOuter = Shader.GetGlobalFloat(CosOuterID);
        float cosInner = Shader.GetGlobalFloat(CosInnerID);
        float range = Shader.GetGlobalFloat(RangeID);

        Vector3 toPixel = worldPos - lightPos;
        float dist = toPixel.magnitude;
        if (dist < 0.0001f || range <= 0f) return 0f;

        float cosAngle = Vector3.Dot(toPixel / dist, lightDir);
        float t = Mathf.Clamp01((cosAngle - cosOuter) / Mathf.Max(cosInner - cosOuter, 0.0001f));
        float cone = t * t * (3f - 2f * t);                 // smoothstep

        float falloff = Mathf.Clamp01(1f - dist / range);
        return cone * falloff * falloff;
    }

    void LateUpdate()
    {
        // If the text changed, it was rebuilt with full alpha: hide it again
        if (tmp.text != lastText)
        {
            lastText = tmp.text;
            alphas = new float[0];
            needsRefresh = true;
        }

        bool lightOn = Shader.GetGlobalFloat(OnID) > 0.5f;
        if (!lightOn && !anyVisible && !needsRefresh) return;   // already hidden, nothing to do

        tmp.ForceMeshUpdate();
        TMP_TextInfo info = tmp.textInfo;

        if (alphas.Length != info.characterCount)
            alphas = new float[info.characterCount];            // new array = all zeros = hidden

        // Whole-text mode: one mask value measured at the center of the text
        float wholeMask = 0f;
        if (!revealPerLetter)
            wholeMask = MaskAt(transform.TransformPoint(tmp.textBounds.center));

        anyVisible = false;

        for (int i = 0; i < info.characterCount; i++)
        {
            TMP_CharacterInfo ch = info.characterInfo[i];
            if (!ch.isVisible) continue;

            float target = wholeMask;
            if (revealPerLetter)
            {
                Vector3 local = (ch.bottomLeft + ch.topRight) * 0.5f;
                target = MaskAt(transform.TransformPoint(local));
            }

            alphas[i] = Mathf.MoveTowards(alphas[i], target, fadeSpeed * Time.deltaTime);
            if (alphas[i] > 0.001f) anyVisible = true;

            Color32 c = textColor;
            c.a = (byte)(Mathf.Clamp01(alphas[i]) * 255f);

            Color32[] colors = info.meshInfo[ch.materialReferenceIndex].colors32;
            int v = ch.vertexIndex;
            colors[v] = colors[v + 1] = colors[v + 2] = colors[v + 3] = c;
        }

        tmp.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
        needsRefresh = false;
    }
}