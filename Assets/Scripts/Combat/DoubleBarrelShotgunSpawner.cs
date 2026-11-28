using System;
using UnityEngine;
using UnityEngine.SceneManagement;

// Normal HomeShip world pickup, using the same lifecycle as the other starter weapons
// (ProtoKineticAcceleratorSpawner / BaseballBatSpawner): one instance per HomeShip load, no duplication
// when the loadout is already in transit through a portal hop.
public class DoubleBarrelShotgunSpawner : MonoBehaviour
{
    // Spare shells beside the gun so the two-shell chamber can actually be reloaded in normal play.
    // BallisticAmmoProvider capacity is 2, so a couple of loose shells is the whole ammo economy here.
    const int SpareShells = 2;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        Spawn(SceneManager.GetActiveScene());
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Spawn(scene);

    static void Spawn(Scene scene)
    {
        if (scene.name != "HomeShip" || PlayerLoadoutCarry.PendingCarry
            || GameObject.Find("DoubleBarrelShotgun") != null) return;
        var hands = UnityEngine.Object.FindFirstObjectByType<HandSystem>();
        var prefab = Resources.Load<GameObject>("WorldItems/DoubleBarrelShotgun");
        if (hands == null || prefab == null)
        {
            Debug.LogError("Double-barrel shotgun: player or prefab missing");
            return;
        }
        Vector3 origin = hands.transform.position;
        var instance = Instantiate(prefab, origin + new Vector3(.75f, .45f), Quaternion.identity);
        instance.name = "DoubleBarrelShotgun";

        var shellPrefab = Resources.Load<GameObject>("WorldItems/ShotgunShell");
        if (shellPrefab == null)
        {
            Debug.LogError("Double-barrel shotgun: shell prefab missing, the chamber cannot be reloaded");
        }
        else
        {
            // 0.78 apart, matching the loot spawner's minimum item separation so each shell is a
            // separate pointer target and can be picked up individually.
            for (int i = 0; i < SpareShells; i++)
            {
                var shell = Instantiate(shellPrefab,
                    origin + new Vector3(1.55f, .45f - .78f * i), Quaternion.identity);
                shell.name = "ShotgunShell";
            }
        }
        Physics2D.SyncTransforms();
        var args = Environment.GetCommandLineArgs();
        if (Array.IndexOf(args, "--shotgun-self-test") >= 0)
            hands.gameObject.AddComponent<ShotgunCombatTest>().Configure(hands, instance.GetComponent<ItemComponent>());
        // Kanban t_e3f9cbfe: the two-handed wield / loot / status-bar test needs the shotgun, the bat, the PKA
        // and one genuinely one-hand item, all of which the HomeShip deck already carries.
        if (Array.IndexOf(args, "--two-hand-wield-self-test") >= 0)
        {
            var bat = FindWorldItem("Baseball bat");
            var pka = FindWorldItem("Proto-kinetic accelerator");
            var bottle = FindWorldItem("Water bottle");
            hands.gameObject.AddComponent<TwoHandWieldTest>().Configure(hands, instance.GetComponent<ItemComponent>(),
                bat, pka, bottle);
        }
    }

    static ItemComponent FindWorldItem(string itemName)
    {
        foreach (var item in UnityEngine.Object.FindObjectsByType<ItemComponent>(FindObjectsSortMode.None))
            if (item != null && item.Definition != null && item.Definition.ItemName == itemName) return item;
        return null;
    }
}
