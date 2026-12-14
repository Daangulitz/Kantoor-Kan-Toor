using UnityEngine;

public class JumscareTrigger : MonoBehaviour
{
    public AudioSource audioSource;

    public Animator animator;

    public void PlayJumpscare()
    {
        if (audioSource != null)
        {
            audioSource.Play();
        }
    }

    public void PlayAnimation()
    {
        if (animator != null)
        {
            animator.SetTrigger("StartDebugScare");
        }
    }

    public void ResetAnimation()
    {
        if (animator != null)
        {
            animator.ResetTrigger("StartDebugScare");
        }
    }
}

