using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;

public class AutoHandAnimator : MonoBehaviour
{
    public enum Mode { HandTracking, Controller, DebugSlider }

    [System.Serializable]
    public class Finger
    {
        public string name;
        [Tooltip("Bones that bend, from base to tip. No metacarpal, no tip or _end bone.")]
        public Transform[] bones;
        [Tooltip("Works out the bend axis of every bone from the rest pose (recommended). Turn off to use Bend Axis below.")]
        public bool useAutoAxis = true;
        [Tooltip("Only used when Use Auto Axis is off. Local axis the bones bend around.")]
        public Vector3 bendAxis = Vector3.right;
        [Tooltip("1 or -1 to flip the bend direction of this finger.")]
        public float bendSign = 1f;
        [Tooltip("Max bend per joint in degrees (controller and debug mode).")]
        public float maxAngle = 75f;

        [HideInInspector] public Quaternion[] restRot;
        [HideInInspector] public Vector3[] axes;
        [HideInInspector] public int[] angleIndex;
        [HideInInspector] public float[] share;
        [HideInInspector] public float[] current;
    }

    [Header("Source")]
    [SerializeField] private Mode mode = Mode.HandTracking;
    [SerializeField] private Handedness handedness = Handedness.Left;

    [Header("Hand root")]
    [SerializeField] private Transform wrist;                                  // the Wrist bone
    [SerializeField] private bool driveWristPose = true;
    [Tooltip("Wrist local axis that points towards the fingers (green arrow in the Scene view).")]
    [SerializeField] private Vector3 wristFingerAxis = Vector3.up;
    [Tooltip("Wrist local axis that points OUT of the palm, the way the palm faces. Try Z, -Z, X, -X until the fingers curl into a fist.")]
    [SerializeField] private Vector3 wristPalmAxis = Vector3.back;
    [Tooltip("Offset in metres, in the space of the tracked hand.")]
    [SerializeField] private Vector3 wristPositionOffset = Vector3.zero;
    [Tooltip("Optional. Empty = the XR Origin in the scene is found automatically.")]
    [SerializeField] private Transform originOverride;

    [Header("Fingers (only the bones that bend)")]
    [SerializeField] private Finger[] fingers = new Finger[5];
    [Tooltip("Flips the curl of all fingers at once.")]
    [SerializeField] private bool invertCurl = false;

    [Header("Controller mode")]
    [SerializeField] private InputActionReference gripAction;
    [SerializeField] private InputActionReference triggerAction;

    [Header("Debug mode (works in the Editor, no headset needed)")]
    [Range(0f, 1f)] [SerializeField] private float debugCurl = 0f;
    [Tooltip("Recalculates the axes every frame in Debug mode, so you can change the Wrist Palm Axis while playing.")]
    [SerializeField] private bool liveTuneInDebug = true;

    [Header("Smoothing and visibility")]
    [SerializeField] private float smoothing = 20f;
    [SerializeField] private bool hideWhenNotTracked = true;

    static readonly string[] FingerNames = { "Thumb", "Index", "Middle", "Ring", "Little" };

    static readonly XRHandJointID[][] Chains =
    {
        new[] { XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal, XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip },
        new[] { XRHandJointID.IndexMetacarpal, XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip },
        new[] { XRHandJointID.MiddleMetacarpal, XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip },
        new[] { XRHandJointID.RingMetacarpal, XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip },
        new[] { XRHandJointID.LittleMetacarpal, XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, XRHandJointID.LittleTip },
    };

    private XRHandSubsystem subsystem;
    private readonly List<XRHandSubsystem> subsystemList = new List<XRHandSubsystem>();
    private Renderer[] renderers;
    private Transform originT;
    private bool lastVisible = true;

    private readonly Vector3[] pointBuf = new Vector3[5];
    private readonly float[] angleBuf = new float[3];
    private readonly float[] curlBuf = new float[5];

    // ---------------------------------------------------------------- setup

    void Reset() => EnsureFingerSlots();
    void OnValidate() => EnsureFingerSlots();

    void EnsureFingerSlots()
    {
        if (fingers == null || fingers.Length != 5)
            System.Array.Resize(ref fingers, 5);

        for (int i = 0; i < 5; i++)
        {
            if (fingers[i] == null)
                fingers[i] = new Finger { maxAngle = i == 0 ? 45f : 75f };
            fingers[i].name = FingerNames[i];
        }
    }

    void Awake()
    {
        renderers = GetComponentsInChildren<Renderer>(true);

        if (originOverride != null) originT = originOverride;
        else
        {
            var xro = FindFirstObjectByType<XROrigin>();
            if (xro != null) originT = xro.Origin.transform;
            else Debug.LogWarning("[AutoHand] No XR Origin found, assign Origin Override.");
        }

        if (AllBonesEmpty()) AutoFindBones();   // fallback if you did not assign anything
        CacheRest();
    }

    void OnEnable()
    {
        if (gripAction != null) gripAction.action.Enable();
        if (triggerAction != null) triggerAction.action.Enable();
    }

    void OnDisable()
    {
        if (gripAction != null) gripAction.action.Disable();
        if (triggerAction != null) triggerAction.action.Disable();
    }

    bool AllBonesEmpty()
    {
        foreach (var f in fingers)
            if (f != null && f.bones != null && f.bones.Length > 0) return false;
        return true;
    }

    // Stores the rest rotation of every bone and decides which tracked angle drives which bone
    void CacheRest()
    {
        for (int fi = 0; fi < fingers.Length; fi++)
        {
            Finger f = fingers[fi];
            if (f == null || f.bones == null) continue;

            int n = f.bones.Length;
            int a = Chains[fi].Length - 2;               // number of tracked bend angles (thumb 2, fingers 3)

            f.restRot = new Quaternion[n];
            f.axes = new Vector3[n];
            f.angleIndex = new int[n];
            f.share = new float[n];
            f.current = new float[n];
            int[] counts = new int[a];

            for (int i = 0; i < n; i++)
            {
                f.restRot[i] = f.bones[i] != null ? f.bones[i].localRotation : Quaternion.identity;
                f.angleIndex[i] = Mathf.Min(a - 1, i * a / n);
                counts[f.angleIndex[i]]++;
            }

            // If several bones share one tracked angle, they split it between them
            for (int i = 0; i < n; i++)
                f.share[i] = 1f / counts[f.angleIndex[i]];
        }

        RecomputeAxes();
    }

    // Puts all bones back in the open rest pose and measures the bend axis of every bone there
    void RecomputeAxes()
    {
        Vector3 palm = wrist != null
            ? wrist.TransformDirection(wristPalmAxis).normalized
            : Vector3.back;

        foreach (Finger f in fingers)
        {
            if (f == null || f.bones == null || f.restRot == null) continue;
            for (int i = 0; i < f.bones.Length; i++)
                if (f.bones[i] != null) f.bones[i].localRotation = f.restRot[i];
        }

        foreach (Finger f in fingers)
        {
            if (f == null || f.bones == null || f.axes == null) continue;
            for (int i = 0; i < f.bones.Length; i++)
                f.axes[i] = ComputeAxis(f, i, palm);
        }
    }

    // Curl axis = finger direction x palm direction, converted into the local space of the bone
    Vector3 ComputeAxis(Finger f, int i, Vector3 palm)
    {
        Transform b = f.bones[i];
        if (b == null || !f.useAutoAxis) return f.bendAxis.normalized;

        Vector3 d = BoneDirection(f, i);
        Vector3 worldAxis = Vector3.Cross(d, palm);
        if (worldAxis.sqrMagnitude < 1e-6f) return f.bendAxis.normalized;

        return b.InverseTransformDirection(worldAxis.normalized).normalized;
    }

    // Direction of a bone = towards the next bone in the list, or towards its own child (tip / _end bone)
    Vector3 BoneDirection(Finger f, int i)
    {
        Transform b = f.bones[i];
        Transform child = null;

        if (i + 1 < f.bones.Length && f.bones[i + 1] != null) child = f.bones[i + 1];
        else if (b.childCount > 0) child = b.GetChild(0);

        Vector3 d = child != null ? child.position - b.position : Vector3.zero;
        if (d.sqrMagnitude < 1e-8f && wrist != null)
            d = wrist.TransformDirection(wristFingerAxis);

        return d.normalized;
    }

    // Right-click the component header > Auto Find Bones
    [ContextMenu("Auto Find Bones")]
    public void AutoFindBones()
    {
        if (wrist == null) { Debug.LogWarning("[AutoHand] Assign the Wrist first."); return; }
        EnsureFingerSlots();

        string[][] keys =
        {
            new[] { "thumb" }, new[] { "index" }, new[] { "middle" }, new[] { "ring" },
            new[] { "little", "pinky", "pinkie" }
        };

        Transform[] all = wrist.GetComponentsInChildren<Transform>(true);

        for (int fi = 0; fi < 5; fi++)
        {
            var found = new List<Transform>();
            foreach (Transform t in all)
            {
                if (t == wrist) continue;
                string n = t.name.ToLowerInvariant();
                if (n.EndsWith("_end") || n.Contains("tip") || n.Contains("meta")) continue;

                foreach (string k in keys[fi])
                    if (n.Contains(k)) { found.Add(t); break; }
            }

            found.Sort((x, y) => Depth(x).CompareTo(Depth(y)));
            fingers[fi].bones = found.ToArray();

            int expected = Chains[fi].Length - 2;
            if (found.Count < expected)
                Debug.LogWarning($"[AutoHand] {FingerNames[fi]}: found {found.Count} bones, expected at least {expected}. " +
                                 "Rename the bones to include the finger name, or drag them in by hand.");
        }

#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(this);
#endif
    }

    int Depth(Transform t)
    {
        int d = 0;
        while (t != null && t != wrist) { t = t.parent; d++; }
        return d;
    }

    // ---------------------------------------------------------------- update

    void LateUpdate()
    {
        switch (mode)
        {
            case Mode.HandTracking:
                UpdateTracked();
                break;

            case Mode.Controller:
                SetVisible(true);
                float grip = Read(gripAction);
                float trigger = Read(triggerAction);
                curlBuf[0] = grip; curlBuf[1] = trigger;
                curlBuf[2] = grip; curlBuf[3] = grip; curlBuf[4] = grip;
                ApplyCurls();
                break;

            case Mode.DebugSlider:
                SetVisible(true);
                if (liveTuneInDebug) RecomputeAxes();
                for (int i = 0; i < 5; i++) curlBuf[i] = debugCurl;
                ApplyCurls();
                break;
        }
    }

    static float Read(InputActionReference r) =>
        r != null && r.action != null ? r.action.ReadValue<float>() : 0f;

    void ApplyCurls()
    {
        for (int i = 0; i < 5; i++)
        {
            Finger f = fingers[i];
            int a = Chains[i].Length - 2;
            for (int k = 0; k < a; k++) angleBuf[k] = curlBuf[i] * f.maxAngle;
            ApplyFinger(f, angleBuf);
        }
    }

    void UpdateTracked()
    {
        if (subsystem == null || !subsystem.running)
        {
            SubsystemManager.GetSubsystems(subsystemList);
            subsystem = subsystemList.Count > 0 ? subsystemList[0] : null;
        }

        if (subsystem == null || !subsystem.running) { SetVisible(false); return; }

        XRHand hand = handedness == Handedness.Left ? subsystem.leftHand : subsystem.rightHand;
        if (!hand.isTracked) { SetVisible(false); return; }

        SetVisible(true);

        if (driveWristPose) PlaceWrist(hand);

        for (int i = 0; i < 5; i++)
        {
            if (TrackedAngles(hand, Chains[i]) > 0)
                ApplyFinger(fingers[i], angleBuf);
        }
    }

    // Bend angle at every joint of a finger chain
    int TrackedAngles(XRHand hand, XRHandJointID[] chain)
    {
        int m = chain.Length;
        for (int i = 0; i < m; i++)
            if (!TryGetWorld(hand, chain[i], out pointBuf[i])) return 0;

        for (int k = 1; k < m - 1; k++)
            angleBuf[k - 1] = Vector3.Angle(pointBuf[k] - pointBuf[k - 1], pointBuf[k + 1] - pointBuf[k]);

        return m - 2;
    }

    void ApplyFinger(Finger f, float[] angles)
    {
        if (f == null || f.bones == null || f.restRot == null) return;

        float t = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
        float sign = f.bendSign * (invertCurl ? -1f : 1f);

        for (int i = 0; i < f.bones.Length; i++)
        {
            Transform b = f.bones[i];
            if (b == null) continue;

            Vector3 axis = (f.useAutoAxis && f.axes != null && f.axes.Length > i)
                ? f.axes[i]
                : f.bendAxis.normalized;

            float target = angles[f.angleIndex[i]] * f.share[i] * sign;
            f.current[i] = Mathf.Lerp(f.current[i], target, t);
            b.localRotation = f.restRot[i] * Quaternion.AngleAxis(f.current[i], axis);
        }
    }

    // Puts the wrist bone on the tracked wrist, using only the model's two wrist axes
    void PlaceWrist(XRHand hand)
    {
        if (wrist == null) return;

        if (!TryGetWorld(hand, XRHandJointID.Wrist, out Vector3 w)) return;
        if (!TryGetWorld(hand, XRHandJointID.MiddleProximal, out Vector3 mid)) return;
        if (!TryGetWorld(hand, XRHandJointID.IndexProximal, out Vector3 idx)) return;
        if (!TryGetWorld(hand, XRHandJointID.LittleProximal, out Vector3 lit)) return;

        Vector3 forward = (mid - w).normalized;
        Vector3 across = Vector3.Cross(idx - w, lit - w);
        Vector3 palmOut = (handedness == Handedness.Left ? across : -across).normalized;
        if (forward.sqrMagnitude < 1e-6f || palmOut.sqrMagnitude < 1e-6f) return;

        Quaternion tracked = Quaternion.LookRotation(forward, palmOut);
        Quaternion model = Quaternion.LookRotation(wristFingerAxis, wristPalmAxis);

        wrist.rotation = tracked * Quaternion.Inverse(model);
        wrist.position = w + tracked * wristPositionOffset;
    }

    bool TryGetWorld(XRHand hand, XRHandJointID id, out Vector3 world)
    {
        world = default;
        if (!hand.GetJoint(id).TryGetPose(out Pose p)) return false;
        world = originT != null ? originT.TransformPoint(p.position) : p.position;
        return true;
    }

    void SetVisible(bool visible)
    {
        if (!hideWhenNotTracked) visible = true;
        if (visible == lastVisible || renderers == null) return;
        lastVisible = visible;
        foreach (Renderer r in renderers)
            if (r != null) r.enabled = visible;
    }

    // Select the object: green arrow = towards the fingers, blue arrow = out of the palm
    void OnDrawGizmosSelected()
    {
        if (wrist == null) return;
        Gizmos.color = Color.green;
        Gizmos.DrawLine(wrist.position, wrist.position + wrist.TransformDirection(wristFingerAxis.normalized) * 0.1f);
        Gizmos.color = Color.blue;
        Gizmos.DrawLine(wrist.position, wrist.position + wrist.TransformDirection(wristPalmAxis.normalized) * 0.1f);
    }
}