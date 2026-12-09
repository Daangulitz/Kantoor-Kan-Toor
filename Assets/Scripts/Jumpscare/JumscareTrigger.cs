using UnityEngine;

public class JumscareTrigger : MonoBehaviour
{
    public AudioSource audioSource;

    public void PlayJumpscare()
    {
        if (audioSource != null)
        {
            audioSource.Play();
        }
    }
}
