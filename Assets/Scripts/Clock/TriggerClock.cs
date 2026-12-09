using UnityEngine;

public class TriggerClock : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private GameTimer gameTimer;
    private float currentTriggerMark;
    [SerializeField] private float clockInterval;
    [SerializeField] private AudioSource clockSound;

    private void Start()
    {
        currentTriggerMark = gameTimer.maxTime - clockInterval;
    }
    private void Update()
    {
        StartTriggerAnimation();
    }

    private void StartTriggerAnimation()
    {

        if (gameTimer.timer - currentTriggerMark <= 0)
        {
            animator.SetTrigger("TriggerClock");
            currentTriggerMark -= clockInterval;
            clockSound.Play();
        }
    }
}
