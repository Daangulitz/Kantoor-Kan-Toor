using System;
using System.Collections;
using UnityEngine;

public class LidScript : MonoBehaviour
{
    [SerializeField] private int screwsNeeded = 4;

    [Tooltip("Seconds until the lid is out of the way after the open animation starts. Gears can only be placed after this. 0 = right away.")]
    [SerializeField] private float openAnimationSeconds = 2f;

    private int screwsDone;
    private bool openingStarted;

    public bool IsOpen { get; private set; }
    public event Action OnOpened;

    public void ScrewDone()
    {
        screwsDone++;

        if (openingStarted || screwsDone < screwsNeeded)
            return;

        openingStarted = true;
        StartCoroutine(OpenRoutine());
    }

    private IEnumerator OpenRoutine()
    {
        Animator animator = GetComponentInParent<Animator>();

        if (animator != null)
            animator.SetTrigger("OpenLit");
        else
            Debug.LogWarning("LidScript: no Animator found in the parents.", this);

        if (openAnimationSeconds > 0f)
            yield return new WaitForSeconds(openAnimationSeconds);

        IsOpen = true;
        OnOpened?.Invoke();
    }
}