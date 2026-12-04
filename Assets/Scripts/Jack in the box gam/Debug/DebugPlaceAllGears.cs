using System.Collections;
using UnityEngine;

public class DebugPlaceAllGears : MonoBehaviour
{
    [SerializeField] private bool placeOnStart = true;

    private IEnumerator Start()
    {
        // Wait one frame so other scripts have subscribed to OnAllGearsCompleted
        yield return null;

        if (placeOnStart)
            PlaceAll();
    }

[ContextMenu("Place all gears")]
public void PlaceAll()
{
    GearIdentity[] gears = FindObjectsByType<GearIdentity>();
    PlacingGear[] sockets = FindObjectsByType<PlacingGear>();
    CompletedEvent[] events = FindObjectsByType<CompletedEvent>();

    Debug.Log($"[DebugPlace] found {gears.Length} gears, {sockets.Length} sockets, {events.Length} CompletedEvent objects");

    foreach (GearIdentity gear in gears)
    {
        PlacingGear target = null;

        foreach (PlacingGear socket in sockets)
        {
            if (socket.Place == gear.GearId && !socket.IsOccupied)
            {
                target = socket;
                break;
            }
        }

        if (target == null)
        {
            Debug.LogWarning($"[DebugPlace] No free socket for {gear.name} (ID {gear.GearId})", gear);
            continue;
        }

        try
        {
            gear.PlaceInSocket(target);
        }
        catch (System.Exception ex)
        {
            Debug.LogException(ex, gear);
        }
    }

    foreach (CompletedEvent e in events)
        Debug.Log($"[DebugPlace] {e.name}: {e.DescribeState()} | AllGearsPlaced={e.AllGearsPlaced}", e);
}
}