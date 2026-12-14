using UnityEngine;

public class PlacingGear : MonoBehaviour
{
    [SerializeField] private HoverMaterial hoverMaterial;
    [SerializeField] private CompletedEvent completedEvent;
    [SerializeField] private GearPlace gearPlace; // which gear belongs in THIS socket
    [SerializeField] private AudioSource cogAudio;

    public enum GearPlace { Gearplace1, Gearplace2, Gearplace3, Gearplace4, Gearplace5, Gearplace6 }

    private GearIdentity occupant;

    public bool IsOccupied { get; private set; }

    public GearPlace Place => gearPlace;

    [SerializeField] private LidScript lid;

    public bool CanAcceptNow => !IsOccupied && (lid == null || lid.IsOpen);

    public Pose SnapPose
    {
        get
        {
            Quaternion rot = transform.rotation * Quaternion.Euler(90f, 0f, 0f);
            return new Pose(transform.position, rot);
        }
    }

    private void Awake()
    {
        if (lid == null)
            lid = FindAnyObjectByType<LidScript>();
            
        if (completedEvent == null)
        {
            Debug.LogError($"Socket '{name}' has no Completed Event assigned.", this);
            return;
        }

        completedEvent.RegisterSocket((int)gearPlace, this);
    }

    private bool Accepts(GearIdentity gear)
    {
        return gear != null && gear.GearId == gearPlace;
        cogAudio.Play();
    }

    private void OnTriggerEnter(Collider other)
    {
        GearIdentity gear = other.GetComponentInParent<GearIdentity>();
        if (Accepts(gear))
            gear.AddSocketInRange(this);
    }

    private void OnTriggerExit(Collider other)
    {
        GearIdentity gear = other.GetComponentInParent<GearIdentity>();
        if (Accepts(gear))
            gear.RemoveSocketInRange(this);
    }

    public void ShowHover()
    {
        if (CanAcceptNow && hoverMaterial != null)
            hoverMaterial.SetHoverMaterial();
    }

    public void HideHover()
    {
        if (hoverMaterial != null)
            hoverMaterial.SetTransparentMaterial();
    }

    public void Occupy(GearIdentity gear)
    {
        occupant = gear;
        IsOccupied = true;
        HideHover();

        gear.transform.SetParent(transform, true);

        if (completedEvent != null)
            completedEvent.SetSocketState((int)gearPlace, true, true);
    }

    public void Free()
    {
        if (occupant != null && occupant.transform.parent == transform)
            occupant.transform.SetParent(occupant.HomeParent, true);

        occupant = null;
        IsOccupied = false;

        if (completedEvent != null)
            completedEvent.SetSocketState((int)gearPlace, false, false);
    }
}