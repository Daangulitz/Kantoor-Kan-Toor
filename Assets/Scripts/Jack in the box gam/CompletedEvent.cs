using System;
using TMPro;
using UnityEngine;

public class CompletedEvent : MonoBehaviour
{
    [SerializeField] private TMP_Text gearCountText; // optional

    private const int SocketCount = 6; // maximum; unused places are simply ignored

    private readonly bool[] occupied = new bool[SocketCount];
    private readonly bool[] correct = new bool[SocketCount];
    private readonly PlacingGear[] sockets = new PlacingGear[SocketCount];

    public event Action OnAllGearsCompleted;

    // True when every socket that exists in the scene has its correct gear
    public bool AllGearsPlaced
    {
        get
        {
            bool anySocket = false;

            for (int i = 0; i < SocketCount; i++)
            {
                if (sockets[i] == null)
                    continue; // unused place

                anySocket = true;

                if (!correct[i])
                    return false;
            }

            return anySocket;
        }
    }

    // Called by every active socket in its Awake
    public void RegisterSocket(int index, PlacingGear socket)
    {
        if (index < 0 || index >= SocketCount)
            return;

        if (sockets[index] != null && sockets[index] != socket)
            Debug.LogError($"Sockets '{sockets[index].name}' and '{socket.name}' both use Gear Place {index + 1}. Every socket needs its own number.", socket);

        sockets[index] = socket;
    }

    public bool IsSocketUsed(int index)
    {
        return index >= 0 && index < SocketCount && sockets[index] != null;
    }

    private void Start()
    {
        UpdateCountText();
    }

    public void SetSocketState(int socketIndex, bool isOccupied, bool isCorrect)
    {
        if (socketIndex < 0 || socketIndex >= SocketCount)
            return;

        bool wasComplete = AllGearsPlaced;

        occupied[socketIndex] = isOccupied;
        correct[socketIndex] = isOccupied && isCorrect;

        UpdateCountText();

        if (!wasComplete && AllGearsPlaced)
            OnAllGearsCompleted?.Invoke();
    }

    public bool IsGearPlaced(int socketIndex)
    {
        return socketIndex >= 0 && socketIndex < SocketCount && correct[socketIndex];
    }

    private void UpdateCountText()
    {
        if (gearCountText == null)
            return;

        int count = 0;
        foreach (bool o in occupied) if (o) count++;
        gearCountText.text = "0" + count;
    }

    public string DescribeState()
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < SocketCount; i++)
        {
            string state = sockets[i] == null ? "unused" : (correct[i] ? "OK" : "empty");
            sb.Append($"Gearplace{i + 1}: {state}   ");
        }
        return sb.ToString();
    }
}