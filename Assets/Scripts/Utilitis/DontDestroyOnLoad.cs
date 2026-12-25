using UnityEngine;

public class DontDestroyThisObject : MonoBehaviour
{
    [SerializeField] private bool Apply = true;
    private void Awake()
    {
        if (!Apply) return;
        DontDestroyOnLoad(this.gameObject);
    }
}