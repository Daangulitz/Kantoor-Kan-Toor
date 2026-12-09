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

        [Tooltip("Tracked bend (sum of the joint angles, degrees) that counts as a full fist. Lower = the fist closes sooner.")]
        public float trackedFullCurl = 230f;

        [Tooltip("Only for 'Auto Fist (start point)': max bend per joint in degrees. X = first joint, Y = second, Z = third.")]
        public Vector3 autoFistAngles = new Vector3(90f, 100f, 65f);

        [HideInInspector] public Quaternion[] openRot;
        [HideInInspector] public Quaternion[] closedRot;
        [HideInInspector] public Vector3[] openPos;
        [HideInInspector] public Vector3[] closedPos;

        [System.NonSerialized] public float current;   // smoothed curl 0..1
    }

    [Header("Source")]
    [SerializeField] private Mode mode = Mode.HandTracking;
    [SerializeField] private Handedness handedness = Handedness.Left;

    [Header("Hand root")]
    [SerializeField] private Transform wrist;                                  // the Wrist bone
    [SerializeField] private bool driveWristPose = true;
    [Tooltip("Wrist local axis that points towards the fingers (green arrow in the Scene view).")]
    [SerializeField] private Vector3 wristFingerAxis = Vector3.up;
    [Tooltip("Wrist local axis that points OUT of the palm, the way the palm faces (blue arrow in the Scene view).")]
    [SerializeField] private Vector3 wristPalmAxis = Vector3.back;
    [Tooltip("Flips the entire hand orientation (forward/backward & palm direction) if the model is facing the wrong way.")]
    [SerializeField] private bool flipHandOrientation = false;
    [Tooltip("Offset in metres, in the space of the tracked hand.")]
    [SerializeField] private Vector3 wristPositionOffset = Vector3.zero;
    [Tooltip("Optional. Empty = the XR Origin in the scene is found automatically.")]
    [SerializeField] private Transform originOverride;

    [Header("Fingers (only the bones that bend)")]
    [SerializeField] private Finger[] fingers = new Finger[5];
    [Tooltip("Also moves the bones between the open and the closed pose (needed if you moved bone positions).")]
    [SerializeField] private bool blendPositions = true;
    [Tooltip("Inverts the animation mapping (Open becomes Closed, Closed becomes Open).")]
    [SerializeField] private bool invertPose = false;
    [Tooltip("Flips the finger curl/bending direction so they curl toward the front (palm side) instead of the back.")]
    [SerializeField] private bool flipFingerCurlDirection = false;

    [Header("Auto fist (only a starting point)")]
    [Tooltip("Tick this if 'Auto Fist' curls the fingers backwards, away from the palm.")]
    [SerializeField] private bool flipAutoFistDirection = false;
    [Tooltip("How far above the curled fingers the thumb rests, as a fraction of the hand length.")]
    [Range(0f, 0.5f)] [SerializeField] private float thumbTuck = 0.1f;

    [Header("Controller mode")]
    [SerializeField] private InputActionReference gripAction;
    [SerializeField] private InputActionReference triggerAction;

    [Header("Debug mode (works in the Editor, no headset needed)")]
    [Range(0f, 1f)] [SerializeField] private float debugCurl = 0f;

    [Header("Hand tracking")]
    [Tooltip("Scales the tracked bend. Below 1 = softer curl, above 1 = stronger curl.")]
    [Range(0.5f, 1.5f)] [SerializeField] private float trackedCurlScale = 1f;
    [Tooltip("Tracked bend (degrees) of a relaxed open hand. It is subtracted, so an open hand gives curl 0.")]
    [SerializeField] private float trackedOpenAngle = 20f;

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

    void Reset() => EnsureFingerSlots();
    void OnValidate() => EnsureFingerSlots();

    void EnsureFingerSlots()
    {
        if (fingers == null || fingers.Length != 5)
            System.Array.Resize(ref fingers, 5);

        for (int i = 0; i < 5; i++)
        {
            if (fingers[i] == null)
                fingers[i] = new Finger();
            fingers[i].name = FingerNames[i];
        }
    }

    [ContextMenu("Reset Fist Settings")]
    public void ResetFistSettings()
    {
        EnsureFingerSlots();
        for (int i = 0; i < 5; i++)
        {
            fingers[i].trackedFullCurl = i == 0 ? 100f : 230f;
            fingers[i].autoFistAngles = i == 0 ? new Vector3(60f, 70f, 0f) : new Vector3(90f, 100f, 65f);
        }
        MarkDirty();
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

        if (AllBonesEmpty()) AutoFindBones();
        EnsurePoses();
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

    bool HasBones(Finger f) => f != null && f.bones != null && f.bones.Length > 0;

    bool HasPose(Finger f, bool closed)
    {
        if (!HasBones(f)) return false;
        int n = f.bones.Length;
        return closed
            ? f.closedRot != null && f.closedPos != null && f.closedRot.Length == n && f.closedPos.Length == n
            : f.openRot != null && f.openPos != null && f.openRot.Length == n && f.openPos.Length == n;
    }

    void Capture(Finger f, bool closed)
    {
        if (!HasBones(f)) return;
        int n = f.bones.Length;
        var rot = new Quaternion[n];
        var pos = new Vector3[n];

        for (int i = 0; i < n; i++)
        {
            Transform b = f.bones[i];
            rot[i] = b != null ? b.localRotation : Quaternion.identity;
            pos[i] = b != null ? b.localPosition : Vector3.zero;
        }

        if (closed) { f.closedRot = rot; f.closedPos = pos; }
        else        { f.openRot = rot;   f.openPos = pos; }
    }

    void ApplyBlend(Finger f, float c)
    {
        if (!HasPose(f, false)) return;
        bool closed = HasPose(f, true);
        if (!closed) c = 0f;

        if (invertPose) c = 1f - c;

        for (int i = 0; i < f.bones.Length; i++)
        {
            Transform b = f.bones[i];
            if (b == null) continue;

            Rec(b);

            Quaternion targetRot = closed ? Quaternion.Slerp(f.openRot[i], f.closedRot[i], c) : f.openRot[i];

            if (flipFingerCurlDirection && closed && c > 0f)
            {
                Quaternion delta = Quaternion.Inverse(f.openRot[i]) * targetRot;
                targetRot = f.openRot[i] * Quaternion.Inverse(delta);
            }

            b.localRotation = targetRot;

            if (blendPositions)
                b.localPosition = closed ? Vector3.Lerp(f.openPos[i], f.closedPos[i], c) : f.openPos[i];
        }
    }

    void ApplyBlendAll(float c)
    {
        foreach (Finger f in fingers) ApplyBlend(f, c);
    }

    void EnsurePoses()
    {
        bool needOpen = false, needClosed = false;
        foreach (Finger f in fingers)
        {
            if (!HasBones(f)) continue;
            if (!HasPose(f, false)) needOpen = true;
            if (!HasPose(f, true)) needClosed = true;
        }

        if (needOpen)
        {
            foreach (Finger f in fingers) Capture(f, false);
        }
        else ApplyBlendAll(0f);

        if (needClosed)
        {
            ComputeAutoFist();
            foreach (Finger f in fingers) Capture(f, true);
            ApplyBlendAll(0f);
        }
    }

    void Rec(Transform t)
    {
#if UNITY_EDITOR
        if (!Application.isPlaying) UnityEditor.Undo.RecordObject(t, "Hand pose");
#endif
    }

    void MarkDirty()
    {
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(this);
        if (UnityEditor.PrefabUtility.IsPartOfPrefabInstance(this))
            UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(this);
#endif
    }

    [ContextMenu("1. Save Open Pose")]
    public void SaveOpenPose()
    {
        EnsureFingerSlots();
        foreach (Finger f in fingers) Capture(f, false);
        MarkDirty();
    }

    [ContextMenu("2. Auto Fist (start point)")]
    public void AutoFist()
    {
        EnsureFingerSlots();
        foreach (Finger f in fingers)
            if (HasBones(f) && !HasPose(f, false)) Capture(f, false);

        ComputeAutoFist();
        MarkDirty();
    }

    [ContextMenu("3. Save Closed Pose")]
    public void SaveClosedPose()
    {
        EnsureFingerSlots();
        foreach (Finger f in fingers) Capture(f, true);
        MarkDirty();
    }

    [ContextMenu("Swap Open and Closed Poses")]
    public void SwapOpenAndClosedPoses()
    {
        EnsureFingerSlots();
        foreach (Finger f in fingers)
        {
            var tempRot = f.openRot;
            var tempPos = f.openPos;
            f.openRot = f.closedRot;
            f.openPos = f.closedPos;
            f.closedRot = tempRot;
            f.closedPos = tempPos;
        }
        MarkDirty();
    }

    [ContextMenu("Show Open Pose")]
    public void ShowOpenPose() => ApplyBlendAll(0f);

    [ContextMenu("Show Closed Pose")]
    public void ShowClosedPose() => ApplyBlendAll(1f);

    void ComputeAutoFist()
    {
        if (wrist == null) return;

        ApplyBlendAll(0f);
        Vector3 palm = AutoPalmNormal();
        int[] order = { 1, 2, 3, 4, 0 };

        foreach (int fi in order)
        {
            Finger f = fingers[fi];
            if (!HasPose(f, false)) continue;

            int n = f.bones.Length;
            int slots = Chains[fi].Length - 2;
            var slotOf = new int[n];
            var counts = new int[slots];

            for (int i = 0; i < n; i++)
            {
                slotOf[i] = Mathf.Min(slots - 1, i * slots / n);
                counts[slotOf[i]]++;
            }

            if (fi == 0)
            {
                Vector3 target = ThumbTarget(palm);
                for (int i = 0; i < n; i++)
                {
                    Transform b = f.bones[i];
                    if (b == null) continue;

                    Vector3 d = BoneDirection(f, i);
                    Vector3 toTarget = target - b.position;
                    if (toTarget.sqrMagnitude < 1e-8f) continue;
                    toTarget.Normalize();

                    Vector3 ax = Vector3.Cross(d, toTarget);
                    if (ax.sqrMagnitude < 1e-8f) continue;

                    float cap = SlotMax(f, slotOf[i]) / counts[slotOf[i]];
                    float angle = Mathf.Min(Vector3.Angle(d, toTarget), cap);

                    Rec(b);
                    b.rotation = Quaternion.AngleAxis(angle, ax.normalized) * b.rotation;
                }
            }
            else
            {
                var axis = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    Transform b = f.bones[i];
                    if (b == null) continue;

                    Vector3 wa = Vector3.Cross(BoneDirection(f, i), palm);
                    axis[i] = wa.sqrMagnitude < 1e-6f ? Vector3.right : b.InverseTransformDirection(wa.normalized);
                }

                for (int i = 0; i < n; i++)
                {
                    Transform b = f.bones[i];
                    if (b == null) continue;

                    float angle = SlotMax(f, slotOf[i]) / counts[slotOf[i]];
                    Rec(b);
                    b.localRotation = f.openRot[i] * Quaternion.AngleAxis(angle, axis[i]);
                }
            }
        }
    }

    float SlotMax(Finger f, int slot) =>
        slot == 0 ? f.autoFistAngles.x : slot == 1 ? f.autoFistAngles.y : f.autoFistAngles.z;

    Transform BoneAt(int fi, int i)
    {
        Finger f = fingers[fi];
        return f != null && f.bones != null && i < f.bones.Length ? f.bones[i] : null;
    }

    Vector3 AutoPalmNormal()
    {
        Vector3 hint = wrist.TransformDirection(wristPalmAxis).normalized;
        Vector3 n = hint;

        Transform idx = BoneAt(1, 0), lit = BoneAt(4, 0);
        if (idx != null && lit != null)
        {
            Vector3 c = Vector3.Cross(idx.position - wrist.position, lit.position - wrist.position);
            if (c.sqrMagnitude > 1e-8f)
            {
                n = c.normalized;
                if (Vector3.Dot(n, hint) < 0f) n = -n;
            }
        }

        return flipAutoFistDirection ? -n : n;
    }

    Vector3 ThumbTarget(Vector3 palm)
    {
        Transform idxP = BoneAt(1, 1) != null ? BoneAt(1, 1) : BoneAt(1, 0);
        Transform midP = BoneAt(2, 1) != null ? BoneAt(2, 1) : BoneAt(2, 0);

        if (idxP == null || midP == null)
        {
            Transform t = BoneAt(0, 0);
            return (t != null ? t.position : wrist.position) + palm * 0.05f;
        }

        Transform knuckle = BoneAt(2, 0);
        float handLength = knuckle != null ? Vector3.Distance(wrist.position, knuckle.position) : 0.1f;

        return (idxP.position + midP.position) * 0.5f + palm * handLength * thumbTuck;
    }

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

    [ContextMenu("Auto Find Bones")]
    public void AutoFindBones()
    {
        if (wrist == null) return;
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
        }

        MarkDirty();
    }

    [ContextMenu("Check Bones")]
    public void CheckBones()
    {
        var skins = GetComponentsInChildren<SkinnedMeshRenderer>(true);
        for (int fi = 0; fi < fingers.Length; fi++)
        {
            Finger f = fingers[fi];
            if (!HasBones(f)) continue;
            foreach (Transform b in f.bones)
            {
                if (b == null) continue;
                bool skinned = false;
                foreach (var s in skins)
                    if (System.Array.IndexOf(s.bones, b) >= 0) { skinned = true; break; }
            }
        }
    }

    int Depth(Transform t)
    {
        int d = 0;
        while (t != null && t != wrist) { t = t.parent; d++; }
        return d;
    }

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
                ApplyFinger(fingers[0], grip);
                ApplyFinger(fingers[1], trigger);
                ApplyFinger(fingers[2], grip);
                ApplyFinger(fingers[3], grip);
                ApplyFinger(fingers[4], grip);
                break;

            case Mode.DebugSlider:
                SetVisible(true);
                for (int i = 0; i < 5; i++) ApplyFinger(fingers[i], debugCurl);
                break;
        }
    }

    static float Read(InputActionReference r) =>
        r != null && r.action != null ? r.action.ReadValue<float>() : 0f;

    void ApplyFinger(Finger f, float target)
    {
        if (f == null) return;
        float t = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
        f.current = Mathf.Lerp(f.current, Mathf.Clamp01(target), t);
        ApplyBlend(f, f.current);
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
            float c = TrackedCurl(hand, i);
            if (c >= 0f) ApplyFinger(fingers[i], c);
        }
    }

    float TrackedCurl(XRHand hand, int fi)
    {
        int a = TrackedAngles(hand, Chains[fi]);
        if (a <= 0) return -1f;

        float sum = 0f;
        for (int k = 0; k < a; k++) sum += angleBuf[k];

        float full = Mathf.Max(trackedOpenAngle + 10f, fingers[fi].trackedFullCurl);
        return Mathf.Clamp01((sum * trackedCurlScale - trackedOpenAngle) / (full - trackedOpenAngle));
    }

    int TrackedAngles(XRHand hand, XRHandJointID[] chain)
    {
        int m = chain.Length;
        for (int i = 0; i < m; i++)
            if (!TryGetWorld(hand, chain[i], out pointBuf[i])) return 0;

        for (int k = 1; k < m - 1; k++)
            angleBuf[k - 1] = Vector3.Angle(pointBuf[k] - pointBuf[k - 1], pointBuf[k + 1] - pointBuf[k]);

        return m - 2;
    }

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

        if (flipHandOrientation)
        {
            forward = -forward;
            palmOut = -palmOut;
        }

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

    void OnDrawGizmosSelected()
    {
        if (wrist == null) return;
        Gizmos.color = Color.green;
        Gizmos.DrawLine(wrist.position, wrist.position + wrist.TransformDirection(wristFingerAxis.normalized) * 0.1f);
        Gizmos.color = Color.blue;
        Gizmos.DrawLine(wrist.position, wrist.position + wrist.TransformDirection(wristPalmAxis.normalized) * 0.1f);
    }
}