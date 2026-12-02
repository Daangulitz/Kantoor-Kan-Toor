using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

public class HandleRotation : MonoBehaviour
{
    [System.Serializable]
    public class GearRotationSettings
    {
        public Transform gear;
        public PlacingGear.GearPlace place;
        public bool invertDirection; // tick this if this gear turns the wrong way
    }

    [Header("Crank (what the hand turns)")]
    [SerializeField] private XRBaseInteractable handleInteractable; // the grip
    [SerializeField] private Transform crankPivot;                  // empty on the axle, parent of arm + grip
    [SerializeField] private Vector3 crankLocalAxis = Vector3.up;   // axle direction in CrankPivot's local space

    [Header("One-way winding")]
    [Tooltip("1 or -1: which way the crank is allowed to turn. Flip it if the crank only moves the wrong way.")]
    [SerializeField] private float windDirection = 1f;
    [Tooltip("How far the hand may fall behind the crank before it counts as 'caught up' again.")]
    [SerializeField] private float maxBacklashDegrees = 15f;

    [Header("Winding progress")]
    [SerializeField] private TMP_Text windText;
    [Tooltip("Total crank rotation for 100%. 3600 = 10 full turns.")]
    [SerializeField] private float degreesToFullyWind = 3600f;

    [Header("Main gear")]
    [SerializeField] private Transform gogwheel;
    [SerializeField] private Vector3 gogwheelLocalAxis = Vector3.up;
    [SerializeField] private float gogwheelDirection = 1f;

    [Header("Gear chain (in order: 6 first, then 5 to 1)")]
    [SerializeField] private CompletedEvent completedEvent;
    [SerializeField] private GearRotationSettings[] gearChain;
    [SerializeField] private Vector3 gearLocalAxis = Vector3.up;

    [Header("Animators")]
    [SerializeField] private Animator LidAnimator;
    [SerializeField] private Animator dollPart;

    private IXRSelectInteractor currentInteractor;
    private Vector3 previousDirection;

    private Vector3 handleLocalPosition;
    private Quaternion handleLocalRotation;

    // One-way tracking (relative to the moment the player grabbed the crank)
    private float handAngle;
    private float crankAngle;

    // Winding progress
    private float windDegrees;
    private bool fullyWound;

    private void Awake()
    {
        handleLocalPosition = handleInteractable.transform.localPosition;
        handleLocalRotation = handleInteractable.transform.localRotation;
    }

    private void Start()
    {
        UpdateWindText();
    }

    private void OnEnable()
    {
        handleInteractable.selectEntered.AddListener(StartTurning);
        handleInteractable.selectExited.AddListener(StopTurning);
    }

    private void OnDisable()
    {
        handleInteractable.selectEntered.RemoveListener(StartTurning);
        handleInteractable.selectExited.RemoveListener(StopTurning);
    }

    private void Update()
    {
        if (currentInteractor == null)
            return;

        if (currentInteractor == null || fullyWound)
            return;

        Transform controller = currentInteractor.GetAttachTransform(handleInteractable);
        Vector3 axis = crankPivot.TransformDirection(crankLocalAxis.normalized);

        Vector3 direction = Vector3.ProjectOnPlane(controller.position - crankPivot.position, axis);
        if (direction.sqrMagnitude < 0.0001f)
            return;

        direction.Normalize();

        float delta = Vector3.SignedAngle(previousDirection, direction, axis);
        previousDirection = direction;

        handAngle += delta * windDirection;
        handAngle = Mathf.Max(handAngle, crankAngle - maxBacklashDegrees);

        if (handAngle <= crankAngle)
            return;

        float step = handAngle - crankAngle;
        crankAngle = handAngle;

        float angle = step * windDirection;

        crankPivot.Rotate(axis, angle, Space.World);
        DriveGears(angle);
        AddWinding(step);
    }

    private void DriveGears(float angle)
    {
        gogwheel.Rotate(gogwheelLocalAxis.normalized, angle * gogwheelDirection, Space.Self);

        float direction = -gogwheelDirection;

        foreach (GearRotationSettings g in gearChain)
        {
            if (!completedEvent.IsSocketUsed((int)g.place))
                continue;

            if (g.gear == null || !completedEvent.IsGearPlaced((int)g.place))
                break;

            float sign = g.invertDirection ? -1f : 1f;
            g.gear.Rotate(gearLocalAxis.normalized, angle * direction * sign, Space.Self);

            direction = -direction;
        }
    }

    private void AddWinding(float degrees)
    {
        if (fullyWound || !completedEvent.AllGearsPlaced)
            return;

        windDegrees = Mathf.Min(windDegrees + degrees, degreesToFullyWind);
        UpdateWindText();

        if (windDegrees >= degreesToFullyWind)
        {
            fullyWound = true;
            OnFullyWound();
        }
    }

    private void UpdateWindText()
    {
        if (windText == null)
            return;

        int percent = Mathf.FloorToInt(windDegrees / degreesToFullyWind * 100f);
        windText.text = percent + "%";
    }

    private void OnFullyWound()
    {
        currentInteractor = null;
        handleInteractable.enabled = false;

        if (LidAnimator != null)
        {
            LidAnimator.SetTrigger("OpenBox");
            dollPart.SetTrigger("HeadOut");
        }
    }

    private void LateUpdate()
    {
        Transform handle = handleInteractable.transform;
        handle.localPosition = handleLocalPosition;
        handle.localRotation = handleLocalRotation;
    }

    private void StartTurning(SelectEnterEventArgs args)
    {
        currentInteractor = args.interactorObject;

        Transform controller = currentInteractor.GetAttachTransform(handleInteractable);
        Vector3 axis = crankPivot.TransformDirection(crankLocalAxis.normalized);

        previousDirection = Vector3.ProjectOnPlane(controller.position - crankPivot.position, axis).normalized;

        handAngle = 0f;
        crankAngle = 0f;
    }

    private void StopTurning(SelectExitEventArgs args)
    {
        currentInteractor = null;
    }

    private void OnDrawGizmosSelected()
    {
        if (crankPivot != null)
        {
            Vector3 a = crankPivot.TransformDirection(crankLocalAxis.normalized);
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(crankPivot.position - a * 0.3f, crankPivot.position + a * 0.3f);
        }

        if (gogwheel != null)
        {
            Vector3 a = gogwheel.TransformDirection(gogwheelLocalAxis.normalized);
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(gogwheel.position - a * 0.3f, gogwheel.position + a * 0.3f);
        }
    }
}