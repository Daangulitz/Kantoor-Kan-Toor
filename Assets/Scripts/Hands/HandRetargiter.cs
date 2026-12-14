using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Hands;

public class HandRetargeter : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private XRHandTrackingEvents trackingEvents;
    [Tooltip("Only used for its joint list. This component is switched off at start.")]
    [SerializeField] private XRHandSkeletonDriver skeletonDriver;
    [Tooltip("Empty = the Root Transform of the skeleton driver.")]
    [SerializeField] private Transform wrist;
    [Tooltip("Optional override. Empty = found automatically, even if the XR Origin is spawned after this hand.")]
    [SerializeField] private Transform trackingSpace;

    [Header("Fit")]
    [SerializeField] private bool matchHandSize = true;
    [SerializeField] private Vector2 sizeRange = new Vector2(0.6f, 1.6f);
    [Tooltip("Metres, in hand space: Z = towards the fingers, Y = palm normal, X = sideways.")]
    [SerializeField] private Vector3 wristOffset = Vector3.zero;
    [Tooltip("Degrees. If the glove is flipped around the fingers, try Z = 180.")]
    [SerializeField] private Vector3 rotationOffset = Vector3.zero;

    [Header("Visibility")]
    [SerializeField] private bool hideWhenNotTracked = true;

    static readonly XRHandJointID[][] Chains =
    {
        new[] { XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal, XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip },
        new[] { XRHandJointID.IndexMetacarpal, XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip },
        new[] { XRHandJointID.MiddleMetacarpal, XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip },
        new[] { XRHandJointID.RingMetacarpal, XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip },
        new[] { XRHandJointID.LittleMetacarpal, XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, XRHandJointID.LittleTip },
    };

    private readonly Dictionary<XRHandJointID, Transform> map = new Dictionary<XRHandJointID, Transform>();
    private Renderer[] renderers;
    private Transform space;
    private bool ready;
    private bool placed;            // true once the hand has been placed on a tracked pose
    private float nextSearchTime;
    private bool warnedNoSpace;

    // Rest pose of the model (it must be an open hand)
    private Quaternion restCorrection = Quaternion.identity;
    private float restLength = 0.1f;
    private Vector3 restLocalScale = Vector3.one;
    private float currentSize = 1f;

    void Reset()
    {
        trackingEvents = GetComponent<XRHandTrackingEvents>();
        skeletonDriver = GetComponent<XRHandSkeletonDriver>();
    }

    void Awake()
    {
        if (trackingEvents == null) trackingEvents = GetComponent<XRHandTrackingEvents>();
        if (skeletonDriver == null) skeletonDriver = GetComponent<XRHandSkeletonDriver>();

        // Build the joint -> transform map from the list you already filled in
        if (skeletonDriver != null)
        {
            if (wrist == null) wrist = skeletonDriver.rootTransform;

            foreach (var r in skeletonDriver.jointTransformReferences)
                if (r.jointTransform != null) map[r.xrHandJointID] = r.jointTransform;

            skeletonDriver.enabled = false;   // two drivers would fight each other
        }

        renderers = GetComponentsInChildren<Renderer>(true);
        ready = CaptureRest();

        EnsureSpace();   // try once now; if the XR Origin is not there yet, it keeps trying later
    }

    // Finds the tracking space. Safe to call every frame: it only searches twice per second.
    bool EnsureSpace()
    {
        if (space != null) return true;       // also false again if the XR Origin was destroyed and respawned

        if (trackingSpace != null)
        {
            space = trackingSpace;
            return true;
        }

        if (Time.unscaledTime < nextSearchTime) return false;
        nextSearchTime = Time.unscaledTime + 0.5f;

        // 1. We are a child of the XR Origin (hand spawned inside the rig)
        XROrigin xro = GetComponentInParent<XROrigin>();

        // 2. Somewhere else in the scene (rig and hand spawned separately)
        if (xro == null) xro = FindFirstObjectByType<XROrigin>();

        if (xro != null && xro.CameraFloorOffsetObject != null)
        {
            space = xro.CameraFloorOffsetObject.transform;
            return true;
        }

        // 3. Fallback: the parent of the main camera is the Camera Offset in a standard rig
        Camera cam = Camera.main;
        if (cam != null && cam.transform.parent != null)
        {
            space = cam.transform.parent;
            return true;
        }

        if (!warnedNoSpace)
        {
            warnedNoSpace = true;
            Debug.LogWarning("[HandRetargeter] Tracking space not found yet, still searching.", this);
        }

        return false;
    }

    // Measures the open rest pose of the model, so the wrist can be matched to the tracked hand
    bool CaptureRest()
    {
        if (wrist == null || trackingEvents == null)
        {
            Debug.LogWarning("[HandRetargeter] Assign the tracking events and the wrist.", this);
            return false;
        }

        if (!map.TryGetValue(XRHandJointID.IndexProximal, out Transform idx) ||
            !map.TryGetValue(XRHandJointID.MiddleProximal, out Transform mid) ||
            !map.TryGetValue(XRHandJointID.LittleProximal, out Transform lit))
        {
            Debug.LogWarning("[HandRetargeter] The joint list needs Index, Middle and Little Proximal.", this);
            return false;
        }

        Vector3 fwd = mid.position - wrist.position;
        Vector3 across = Vector3.Cross(idx.position - wrist.position, lit.position - wrist.position);
        if (fwd.sqrMagnitude < 1e-8f || across.sqrMagnitude < 1e-10f)
        {
            Debug.LogWarning("[HandRetargeter] The model must be in an open rest pose.", this);
            return false;
        }

        Quaternion restFrame = Quaternion.LookRotation(fwd, across);
        restCorrection = Quaternion.Inverse(restFrame) * wrist.rotation;
        restLength = fwd.magnitude;
        restLocalScale = wrist.localScale;
        return true;
    }

    void OnEnable()
    {
        if (trackingEvents == null) return;
        trackingEvents.jointsUpdated.AddListener(OnJointsUpdated);
        trackingEvents.trackingChanged.AddListener(OnTrackingChanged);

        placed = false;
        UpdateVisibility();   // hidden until the first correct placement, so there is no flash at the spawn point
    }

    void OnDisable()
    {
        if (trackingEvents == null) return;
        trackingEvents.jointsUpdated.RemoveListener(OnJointsUpdated);
        trackingEvents.trackingChanged.RemoveListener(OnTrackingChanged);
    }

    void OnTrackingChanged(bool tracked)
    {
        if (!tracked) placed = false;   // tracking lost: hide until placed again
        UpdateVisibility();
    }

    void UpdateVisibility()
    {
        bool visible = !hideWhenNotTracked || placed;
        if (renderers == null) return;
        foreach (Renderer r in renderers)
            if (r != null) r.enabled = visible;
    }

    bool TryGetPos(XRHand hand, XRHandJointID id, out Vector3 p)
    {
        p = default;
        if (!hand.GetJoint(id).TryGetPose(out Pose pose)) return false;
        p = space != null ? space.TransformPoint(pose.position) : pose.position;
        return true;
    }

    void OnJointsUpdated(XRHandJointsUpdatedEventArgs args)
    {
        if (!ready) return;
        if (!EnsureSpace()) return;     // never place the hand with a wrong space
        XRHand hand = args.hand;

        // 1. Wrist: position, rotation and size, all in world space
        if (!TryGetPos(hand, XRHandJointID.Wrist, out Vector3 w) ||
            !TryGetPos(hand, XRHandJointID.IndexProximal, out Vector3 idx) ||
            !TryGetPos(hand, XRHandJointID.MiddleProximal, out Vector3 mid) ||
            !TryGetPos(hand, XRHandJointID.LittleProximal, out Vector3 lit))
            return;

        Vector3 fwd = mid - w;
        Vector3 across = Vector3.Cross(idx - w, lit - w);
        if (fwd.sqrMagnitude < 1e-8f || across.sqrMagnitude < 1e-10f) return;

        Quaternion frame = Quaternion.LookRotation(fwd, across);

        if (matchHandSize)
        {
            float s = Mathf.Clamp(fwd.magnitude / restLength, sizeRange.x, sizeRange.y);
            currentSize = placed ? Mathf.Lerp(currentSize, s, 0.2f) : s;   // first frame: snap to size
            wrist.localScale = restLocalScale * currentSize;
        }

        wrist.rotation = frame * Quaternion.Euler(rotationOffset) * restCorrection;
        wrist.position = w + frame * wristOffset;

        // 2. Fingers: rotate every bone so it points at the next tracked joint
        foreach (XRHandJointID[] chain in Chains)
        {
            for (int k = 0; k < chain.Length - 1; k++)
            {
                if (!map.TryGetValue(chain[k], out Transform t)) continue;

                // next joint of this finger that has a bone
                Transform next = null;
                XRHandJointID nextId = default;
                for (int j = k + 1; j < chain.Length; j++)
                {
                    if (map.TryGetValue(chain[j], out next)) { nextId = chain[j]; break; }
                }
                if (next == null) continue;

                if (!TryGetPos(hand, chain[k], out Vector3 a) || !TryGetPos(hand, nextId, out Vector3 b)) continue;

                Vector3 want = b - a;
                Vector3 cur = next.position - t.position;
                if (want.sqrMagnitude < 1e-8f || cur.sqrMagnitude < 1e-8f) continue;

                t.rotation = Quaternion.FromToRotation(cur, want) * t.rotation;
            }
        }

        // 3. Placed correctly: show the hand
        if (!placed)
        {
            placed = true;
            UpdateVisibility();
        }
    }
}