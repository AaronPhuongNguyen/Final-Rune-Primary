using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Opens and closes two groups of GameObjects as opposites.
/// Wire Open / Close / Toggle / SetOpen into AutoTriggerPanel events (or a Button) in the Inspector.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(AutoTriggerPanel))]
public sealed class OpenAndCloseHandler : MonoBehaviour
{
    [Header("Targets")]
    [Tooltip("Activated on Open, deactivated on Close")]
    [SerializeField] private List<GameObject> ToOpen = new List<GameObject>();

    [Tooltip("Deactivated on Open, activated on Close")]
    [SerializeField] private List<GameObject> ToClose = new List<GameObject>();

    [Header("State")]
    [Tooltip("Set this to match the scene at start, so the first Toggle goes the right way")]
    [SerializeField] private bool isOpen;

    public bool IsOpen => isOpen;

    public void Open() => SetOpen(true);
    public void Close() => SetOpen(false);
    public void Toggle() => SetOpen(!isOpen);

    public void SetOpen(bool open)
    {
        isOpen = open;

        // Deactivate first, so both groups are never active together
        SetActive(open ? ToClose : ToOpen, false);
        SetActive(open ? ToOpen : ToClose, true);
    }

    private static void SetActive(List<GameObject> targets, bool active)
    {
        // for loop: no enumerator, safe with empty or destroyed slots
        for (int i = 0; i < targets.Count; i++)
        {
            GameObject target = targets[i];
            if (target != null && target.activeSelf != active)
                target.SetActive(active);
        }
    }
}