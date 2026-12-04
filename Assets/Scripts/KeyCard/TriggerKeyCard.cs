using UnityEngine;

public class TriggerKeyCard : MonoBehaviour
{
    [SerializeField] private Animator animator;

    public void TriggerCard()
    {
        animator.SetTrigger("TriggerCard");
    }
}
