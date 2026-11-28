using UnityEditor;
using UnityEngine;

// Batchmode acceptance gate; runtime interaction tests live in CombatVerification.
public static class ShotgunVerification
{
    public static void CheckAssets()
    {
        var gun = Resources.Load<GameObject>("WorldItems/DoubleBarrelShotgun");
        if (gun == null) throw new System.Exception("SHOTGUN_RED: obtainable world prefab is missing");
        if (gun.GetComponent<ItemComponent>() == null || gun.GetComponent<RangedWeapon>() == null)
            throw new System.Exception("Shotgun must use the existing item and ranged weapon systems");
        if (gun.GetComponent("ShotgunAmmo") == null)
            throw new System.Exception("Shotgun needs finite shell state");
        Debug.Log("SHOTGUN_ASSETS_PASS");
    }
}
