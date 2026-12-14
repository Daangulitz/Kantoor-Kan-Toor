using UnityEngine;
using UnityEngine.SceneManagement;

public class FromMainMenuToGameScene : MonoBehaviour
{
    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("KeyDoll"))
        {
            SceneManager.LoadScene("DaanScene");
        }
    }
}
