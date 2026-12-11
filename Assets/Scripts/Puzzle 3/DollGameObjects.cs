using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

public class DollGameObjects : MonoBehaviour
{
    [SerializeField] private GameObject HeadObject;
    [SerializeField] private XRGrabInteractable grabableObject;

    [SerializeField] private Rigidbody headRigidbody;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Awake()
    {
        grabableObject.enabled = false;
    }

    // Update is called once per frame
    public void ShowObjects()
    {
        HeadObject.transform.parent = null;
        grabableObject.enabled = true;
        headRigidbody.isKinematic = false;
    }
}
