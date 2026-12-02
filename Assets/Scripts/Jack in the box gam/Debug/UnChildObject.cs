using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables; // namespace differs by XRI version

public class UnChildObject : MonoBehaviour
{
    public void UnChild()
    {
        var grab = GetComponent<XRGrabInteractable>();
        if (grab != null)
            grab.retainTransformParent = false;

        transform.SetParent(null);

        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null)
            rb.isKinematic = false;
    }
}