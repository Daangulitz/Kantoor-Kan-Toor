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
    [SerializeField] private XRBaseInteractable handleInteractable; 
    [SerializeField] private Transform crankPivot;                  
    [SerializeField] private Vector3 crankLocalAxis = Vector3.up;

    [Header("One-way winding")]
    [Tooltip("1 or -1: which way the crank is allowed to turn. Flip it if the crank only moves the wrong way.")]
    [SerializeField] private float windDirection = 1f;
    [Tooltip("How far the hand may fall behind the crank before it counts as 'caught up' again.")]
    [SerializeField] private float maxBacklashDegrees = 15f;

    [Header("Speed limit")]
    [Tooltip("Max crank speed in degrees per second. 360 = one full turn per second. 0 = no limit.")]
    [SerializeField] private float maxDegreesPerSecond = 360f;
    [Tooltip("How far the hand may get ahead of the crank. The crank catches up at the speed limit.")]
    [SerializeField] private float maxLagDegrees = 45f;

    [Header("Music (speed and pitch follow the crank)")]
    [SerializeField] private AudioSource jingleSource;
    [SerializeField] private float minPitch = 0.7f;
    [SerializeField] private float maxPitch = 1.5f;
    [Range(0f, 1f)]
    [SerializeField] private float jingleVolume = 1f;

    [Header("Gear sound (mechanical: only a little slower and quieter)")]
    [SerializeField] private AudioSource gearsSource;
    [SerializeField] private float gearsMinPitch = 0.92f;
    [SerializeField] private float gearsMaxPitch = 1.1f;
    [Range(0f, 1f)]
    [SerializeField] private float gearsMinVolume = 0.5f;
    [Range(0f, 1f)]
    [SerializeField] private float gearsMaxVolume = 1f;

    [Header("Bang Sound (when fully wound)")]
    [SerializeField] private AudioSource bangSource;

    [Header("Winding progress")]
    [SerializeField] private TMP_Text windText;
    [Tooltip("Total crank rotation for 100%. 3600 = 10 full turns.")]
    [SerializeField] private float degreesToFullyWind = 3600f;

    [Header("Main gear")]
    [SerializeField] private Transform gogwheel;
    [SerializeField] private Vector3 gogwheelLocalAxis = Vector3.up;
    [SerializeField] private float gogwheelDirection = 1f;

    [Header("Gear chain (in order: first gear to last)")]
    [SerializeField] private CompletedEvent completedEvent;
    [SerializeField] private GearRotationSettings[] gearChain;
    [SerializeField] private Vector3 gearLocalAxis = Vector3.up;

    [Header("Animators")]
    [SerializeField] private Animator LidAnimator;
    [SerializeField] private Animator dollPart;

    private const float MinSpeedForSound = 10f;        // degrees per second
    private const float SpeedSmoothing = 8f;
    private const float MusicFadeSpeed = 6f;
    private const float GearsFadeSpeed = 12f;
    private const float FallbackReferenceSpeed = 360f; // used for the pitch when there is no speed limit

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

    // Jingle
    private float smoothedSpeed;

    private void Awake()
    {
        handleLocalPosition = handleInteractable.transform.localPosition;
        handleLocalRotation = handleInteractable.transform.localRotation;

        if (jingleSource != null)
        {
            SetupLoop(jingleSource);
            SetupLoop(gearsSource);
        }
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
        if (currentInteractor == null || fullyWound)
        {
            UpdateAudio(0f);
            return;
        }

        Transform controller = currentInteractor.GetAttachTransform(handleInteractable);
        Vector3 axis = crankPivot.TransformDirection(crankLocalAxis.normalized);

        Vector3 direction = Vector3.ProjectOnPlane(controller.position - crankPivot.position, axis);

        if (direction.sqrMagnitude >= 0.0001f)
        {
            direction.Normalize();

            float delta = Vector3.SignedAngle(previousDirection, direction, axis);
            previousDirection = direction;

            // One-way: only movement in the winding direction counts
            handAngle += delta * windDirection;
            handAngle = Mathf.Max(handAngle, crankAngle - maxBacklashDegrees);
            handAngle = Mathf.Min(handAngle, crankAngle + maxLagDegrees);
        }

        // How far the crank still has to go to reach the hand, limited by the speed limit
        float wanted = handAngle - crankAngle;
        float maxStep = maxDegreesPerSecond > 0f ? maxDegreesPerSecond * Time.deltaTime : float.MaxValue;
        float step = Mathf.Clamp(wanted, 0f, maxStep);

        if (step > 0f)
        {
            crankAngle += step;
            float angle = step * windDirection;

            crankPivot.Rotate(axis, angle, Space.World);
            DriveGears(angle);
            AddWinding(step);
        }

        float speed = Time.deltaTime > 0f ? step / Time.deltaTime : 0f;
        UpdateAudio(fullyWound ? 0f : speed);
    }

    private void UpdateAudio(float degreesPerSecond)
    {
        // Smooth the speed so the sound doesn't jitter with every small hand movement
        smoothedSpeed = Mathf.Lerp(smoothedSpeed, degreesPerSecond, 1f - Mathf.Exp(-SpeedSmoothing * Time.deltaTime));

        bool moving = smoothedSpeed > MinSpeedForSound && completedEvent.AllGearsPlaced;

        float reference = maxDegreesPerSecond > 0f ? maxDegreesPerSecond : FallbackReferenceSpeed;
        float t = Mathf.Clamp01(smoothedSpeed / reference);

        // Music: speed and pitch follow the crank strongly
        UpdateLoop(jingleSource, moving,
            Mathf.Lerp(minPitch, maxPitch, t),
            jingleVolume,
            MusicFadeSpeed);

        // Gears: barely changes in pitch, but gets louder the faster you turn
        UpdateLoop(gearsSource, moving,
            Mathf.Lerp(gearsMinPitch, gearsMaxPitch, t),
            Mathf.Lerp(gearsMinVolume, gearsMaxVolume, t),
            GearsFadeSpeed);
    }

    private void UpdateLoop(AudioSource source, bool active, float pitch, float volume, float fadeSpeed)
    {
        if (source == null)
            return;

        source.pitch = pitch;

        float targetVolume = active ? volume : 0f;
        source.volume = Mathf.MoveTowards(source.volume, targetVolume, fadeSpeed * Time.deltaTime);

        if (active)
        {
            if (!source.isPlaying)
            {
                source.UnPause();        // continue where it was paused
                if (!source.isPlaying)
                    source.Play();       // first time: start from the beginning
            }
        }
        else if (source.isPlaying && source.volume <= 0.001f)
        {
            source.Pause();
        }
    }

    private void SetupLoop(AudioSource source)
    {
        if (source == null)
            return;

        source.loop = true;
        source.playOnAwake = false;
        source.volume = 0f;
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
        // Lock the crank: release the grip and make it ungrabbable
        currentInteractor = null;
        handleInteractable.enabled = false;
        bangSource.Play();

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