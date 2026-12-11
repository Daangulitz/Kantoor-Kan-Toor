using UnityEngine;

public class DollShuffle : MonoBehaviour
{
    [SerializeField] private DollSpawner dollSpawner;
    [SerializeField] private string ignoreNamePrefix = "Arm";    // anything whose name starts with this is not a doll

    [SerializeField] private GameObject[] FOVTrackers;           // only the spawned dolls
    [SerializeField] private bool[] FOVTrackersInView;           // true = this doll is OUT of view (same meaning as before)

    private readonly System.Collections.Generic.List<GameObject> dolls = new System.Collections.Generic.List<GameObject>();
    private readonly Plane[] planes = new Plane[6];
    private Camera cam;
    private bool shuffleCooldown = false;

    void Update()
    {
        if (dollSpawner == null) return;

        if (cam == null)
        {
            cam = Camera.main;
            if (cam == null) return;
        }

        // Only the real dolls: skip destroyed objects and the arms
        dolls.Clear();
        foreach (GameObject go in dollSpawner.spawnedDolls)
        {
            if (go == null) continue;
            if (!string.IsNullOrEmpty(ignoreNamePrefix) && go.name.StartsWith(ignoreNamePrefix)) continue;
            dolls.Add(go);
        }

        FOVTrackers = dolls.ToArray();

        // Keep the second array the same size as the first one
        if (FOVTrackersInView == null || FOVTrackersInView.Length != FOVTrackers.Length)
            FOVTrackersInView = new bool[FOVTrackers.Length];

        GeometryUtility.CalculateFrustumPlanes(cam, planes);

        bool allOutOfView = true;

        for (int i = 0; i < FOVTrackers.Length; i++)
        {
            Collider col = FOVTrackers[i].GetComponentInChildren<Collider>();
            bool visible = col != null && GeometryUtility.TestPlanesAABB(planes, col.bounds);

            FOVTrackersInView[i] = !visible;     // true = out of view

            if (visible)
            {
                allOutOfView = false;
                shuffleCooldown = true;          // a doll has been seen, so the next time all are out of view we shuffle
            }
        }

        if (FOVTrackers.Length > 0 && allOutOfView && shuffleCooldown)
        {
            dollSpawner.ReplaceDolls();
            shuffleCooldown = false;
        }
    }
}