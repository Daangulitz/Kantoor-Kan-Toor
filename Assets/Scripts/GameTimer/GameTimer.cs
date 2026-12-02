using UnityEngine;

public class GameTimer : MonoBehaviour
{
    [SerializeField] private float timer;
    [SerializeField] private float maxTime;
    [SerializeField] private Animator animator;
    [SerializeField] private GameObject jumpscareDoll;

    private void Start()
    {
        timer = maxTime;
    }

    private void Update()
    {
        ActiveTimer();
    }

    private void ActiveTimer()
    {
        timer -= Time.deltaTime;
        if (timer <= 0)
        {
            ActivateJumpscare();
        }
    }

    private void ActivateJumpscare()
    {
        jumpscareDoll.SetActive(true);
        animator.SetTrigger("StartCreep");
    }
}
