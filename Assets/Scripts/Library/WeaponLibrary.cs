using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "WeaponLib", menuName = "Lib/Weapon")]
public class WeaponLibrary : ScriptableObject
{
    [SerializeField] private List<Weapon> weapons = new List<Weapon>();

    public IReadOnlyList<Weapon> Weapons => weapons;

    // The library entry itself. Don't modify it at runtime, use CreateCopy.
    public Weapon Get(int id) => id >= 0 && id < weapons.Count ? weapons[id] : null;

    // First match. Use the ID when two weapons share a name.
    public Weapon Get(string weaponName)
        => weapons.Find(w => string.Equals(w.Name, weaponName, StringComparison.OrdinalIgnoreCase));

    public Weapon CreateCopy(int id) => Get(id)?.Clone();
    public Weapon CreateCopy(string weaponName) => Get(weaponName)?.Clone();

    // Loads every weapon's sounds early, so the first shot isn't silent or late.
    public void Preload()
    {
        foreach (var weapon in weapons) weapon.Preload();
    }

    private void OnValidate()
    {
        for (int i = 0; i < weapons.Count; i++) weapons[i].ID = i;
    }
}

[Serializable]
public class Weapon
{
    [Header("Infomation")]
    public int ID; // set from the index in the library
    public string Name = "Gun";
    public bool IsUnlocked = false;

    [Header("Runtime asset")]
    public Sprite VisualSprite;
    public AudioClip ShootingSound;
    public AudioClip ReloadingSound;
    [Tooltip("Optional. Empty = the one on PawnWeapon.")]
    public BulletVisual BulletPrefab;

    [Header("Attribute")]
    public float Damage = 15f;
    [Range(0f, 1f)] public float Precision = 0.9f;  // 0.9 = shots land within 10% of the aim distance
    [Min(0.1f)] public float Stability = 1f;        // higher = slower spread, faster recovery
    [Min(0.1f)] public float EffectiveRange = 20f;  // full damage up to here
    [Min(0.1f)] public float Manipulation = 1f;     // reload and carry speed
    [Min(0f)] public float ReloadingTime = 3f;
    [Min(1)] public int MaxMagazine = 31;
    [Min(1)] public int RPM = 680;
    [Min(1)] public int MuzzleVelocity = 150;

    public Weapon Clone() => (Weapon)MemberwiseClone();

    public void Preload()
    {
        Load(ShootingSound);
        Load(ReloadingSound);
    }

    private static void Load(AudioClip clip)
    {
        if (clip != null && clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
    }
}