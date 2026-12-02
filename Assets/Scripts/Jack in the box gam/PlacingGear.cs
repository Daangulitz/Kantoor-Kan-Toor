using UnityEngine;

public class PlacingGear : MonoBehaviour
{
    [SerializeField] private HoverMaterial hoverMaterial;
    [SerializeField] private CompletedEvent completedEvent;
    [SerializeField] private GearPlace gearPlace; // which gear belongs in THIS socket

    public enum GearPlace { Gearplace1, Gearplace2, Gearplace3, Gearplace4, Gearplace5, Gearplace6 }

    private GearIdentity occupant;

    public bool IsOccupied { get; private set; }

    public Pose SnapPose
    {
        get
        {
            Quaternion rot = transform.rotation * Quaternion.Euler(90f, 0f, 0f);
            return new Pose(transform.position, rot);
        }
    }

    // Only the gear that belongs in this socket is accepted
    private bool Accepts(GearIdentity gear)
    {
        return gear != null && gear.GearId == gearPlace;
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
        if (!IsOccupied && hoverMaterial != null)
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

        // Only the correct gear can get here, so the socket is always correct
        completedEvent.SetSocketState((int)gearPlace, true, true);
    }

    public void Free()
    {
        if (occupant != null && occupant.transform.parent == transform)
            occupant.transform.SetParent(occupant.HomeParent, true);

        occupant = null;
        IsOccupied = false;
        completedEvent.SetSocketState((int)gearPlace, false, false);
    }
}