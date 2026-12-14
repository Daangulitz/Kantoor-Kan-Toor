using UnityEngine;

public class TriggerKeyCard : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private AudioSource insertCard;

    public void TriggerCard()
    {
        animator.SetTrigger("TriggerCard");
        insertCard.Play();
    }
}
