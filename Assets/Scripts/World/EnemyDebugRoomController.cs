using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

// Enemy behavior & pathfinding debug room controller for DebugArena.
// Provides hotkeys (F1-F10) and an on-screen spawner overlay in DebugArena, plus the opt-in
// `--enemy-behavior-self-test` verification harness.
public class EnemyDebugRoomController : MonoBehaviour
{
    const string TargetScene = "DebugArena";
    const string SelfTestFlag = "--enemy-behavior-self-test";

    static readonly string[] PrefabOrder =
    {
        "FleshHugger",
        "FleshGolem",
        "BroodTender",
        "Shellback",
        "XenoSpitter"
    };

    readonly Dictionary<string, GameObject> prefabs = new();
    readonly List<GameObject> spawnedEnemies = new();
    PlayerMovement player;
    Health playerHealth;
    Tilemap floorMap;
    Transform spawnedRoot;
    bool showPanel = true;
    bool godMode;
    string lastAction = "Ready";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        AttachIfDebugArena(SceneManager.GetActiveScene());
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => AttachIfDebugArena(scene);

    static void AttachIfDebugArena(Scene scene)
    {
        if (scene.name != TargetScene || FindAnyObjectByType<EnemyDebugRoomController>() != null) return;
        var host = new GameObject("EnemyDebugRoomController");
        host.AddComponent<EnemyDebugRoomController>();
    }

    void Start()
    {
        player = FindAnyObjectByType<PlayerMovement>();
        playerHealth = player != null ? player.GetComponent<Health>() : null;
        floorMap = GridPathfinder.FindSceneFloor(gameObject.scene);

        var rootGo = GameObject.Find("Enemies");
        spawnedRoot = rootGo != null ? rootGo.transform : null;

        ResolvePrefabs();
        if (Array.IndexOf(Environment.GetCommandLineArgs(), SelfTestFlag) >= 0)
        {
            godMode = true;
            StartCoroutine(RunSelfTest());
        }
    }

    void ResolvePrefabs()
    {
        prefabs.Clear();
        var generator = FindAnyObjectByType<CombatRoomGenerator>();
        if (generator != null)
        {
            var field = typeof(CombatRoomGenerator).GetField("enemyPrefabs",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (field?.GetValue(generator) is List<GameObject> list)
            {
                foreach (var prefab in list)
                    if (prefab != null && !prefabs.ContainsKey(prefab.name))
                        prefabs[prefab.name] = prefab;
            }
        }
    }

    void Update()
    {
        if (godMode && playerHealth != null && playerHealth.CurrentHP < playerHealth.MaxHP)
            playerHealth.ResetToFull();

        var kb = Keyboard.current;
        if (kb == null || Array.IndexOf(Environment.GetCommandLineArgs(), SelfTestFlag) >= 0) return;

        if (kb.f9Key.wasPressedThisFrame) showPanel = !showPanel;
        if (kb.f1Key.wasPressedThisFrame) SpawnSingle("FleshHugger", 3.5f);
        if (kb.f2Key.wasPressedThisFrame) SpawnSingle("FleshGolem", 3.5f);
        if (kb.f3Key.wasPressedThisFrame) SpawnSingle("BroodTender", 3.5f);
        if (kb.f4Key.wasPressedThisFrame) SpawnSingle("Shellback", 3.5f);
        if (kb.f5Key.wasPressedThisFrame) SpawnSingle("XenoSpitter", 4.5f);
        if (kb.f6Key.wasPressedThisFrame) SpawnHealerPair();
        if (kb.f7Key.wasPressedThisFrame) SpawnGolemThrowPair();
        if (kb.f8Key.wasPressedThisFrame) ClearAllEnemies();
        if (kb.f10Key.wasPressedThisFrame)
        {
            godMode = !godMode;
            lastAction = godMode ? "God mode ON" : "God mode OFF";
        }
    }

    public GameObject SpawnEnemyAt(string prefabName, Vector2 worldPos)
    {
        if (!prefabs.TryGetValue(prefabName, out var prefab) || prefab == null)
        {
            Debug.LogError($"EnemyDebugRoomController: prefab '{prefabName}' missing.");
            return null;
        }
        var enemy = Instantiate(prefab, worldPos, Quaternion.identity, spawnedRoot);
        var mov = enemy.GetComponent<MobMovement>();
        if (mov != null)
        {
            if (floorMap != null) mov.SetNavigationFloor(floorMap);
            if (player != null) mov.SetTarget(player.gameObject);
        }
        spawnedEnemies.Add(enemy);
        Physics2D.SyncTransforms();
        return enemy;
    }

    public void ClearAllEnemies()
    {
        foreach (var mob in FindObjectsByType<MobMovement>(FindObjectsSortMode.None))
            if (mob != null && mob.gameObject.scene == gameObject.scene)
                Destroy(mob.gameObject);
        spawnedEnemies.Clear();
        lastAction = "Cleared all enemies";
    }

    Vector2 FindClearFloorOffset(float distance)
    {
        Vector2 origin = player != null ? (Vector2)player.transform.position : Vector2.zero;
        Vector2 facing = player != null ? player.AimDirection : Vector2.right;
        if (facing.sqrMagnitude < 0.01f) facing = Vector2.right;

        float[] angles = { 0f, 30f, -30f, 60f, -60f, 90f, -90f, 135f, -135f, 180f };
        for (int i = 0; i < angles.Length; i++)
        {
            Vector2 dir = (Quaternion.Euler(0f, 0f, angles[i]) * facing).normalized;
            Vector2 candidate = origin + dir * distance;
            if (IsFloorClear(origin, candidate)) return candidate;
        }
        return origin + facing * distance;
    }

    bool IsFloorClear(Vector2 from, Vector2 to)
    {
        if (floorMap != null && !floorMap.HasTile(floorMap.WorldToCell(to))) return false;
        Vector2 delta = to - from;
        var hits = Physics2D.RaycastAll(from, delta.normalized, delta.magnitude);
        foreach (var hit in hits)
        {
            if (hit.collider == null || hit.collider.isTrigger) continue;
            if (player != null && hit.collider.transform.IsChildOf(player.transform)) continue;
            if (hit.collider.GetComponent<MobMovement>() != null) continue;
            return false;
        }
        return true;
    }

    void SpawnSingle(string prefabName, float dist)
    {
        var pos = FindClearFloorOffset(dist);
        SpawnEnemyAt(prefabName, pos);
        lastAction = $"Spawned {prefabName}";
    }

    void SpawnHealerPair()
    {
        Vector2 basePos = FindClearFloorOffset(3.6f);
        var hugger = SpawnEnemyAt("FleshHugger", basePos);
        if (hugger != null && hugger.TryGetComponent(out Health h)) h.TakeDamage(h.MaxHP * 0.5f);
        Vector2 offset = FindClearFloorOffset(5.2f);
        if ((offset - basePos).sqrMagnitude < 1f) offset = basePos + Vector2.right * 1.4f;
        SpawnEnemyAt("BroodTender", offset);
        lastAction = "Spawned BroodTender + Wounded Hugger";
    }

    void SpawnGolemThrowPair()
    {
        Vector2 origin = player != null ? (Vector2)player.transform.position : Vector2.zero;
        Vector2 golemPos = FindClearFloorOffset(4.2f);
        Vector2 dir = (golemPos - origin).normalized;
        SpawnEnemyAt("FleshHugger", origin + dir * 2.5f);
        SpawnEnemyAt("FleshGolem", golemPos);
        lastAction = "Spawned FleshGolem + Blocking Hugger";
    }

    void OnGUI()
    {
        if (!showPanel) return;
        float w = 265f;
        float h = 275f;
        GUILayout.BeginArea(new Rect(12f, 92f, w, h), GUI.skin.box);
        GUILayout.Label("<b>Enemy Behavior Debug Room (F9)</b>");
        GUILayout.Label($"Status: {lastAction} | God(F10): {(godMode ? "ON" : "OFF")}");
        if (GUILayout.Button("F1: Spawn FleshHugger")) SpawnSingle("FleshHugger", 3.5f);
        if (GUILayout.Button("F2: Spawn FleshGolem")) SpawnSingle("FleshGolem", 3.5f);
        if (GUILayout.Button("F3: Spawn BroodTender")) SpawnSingle("BroodTender", 3.5f);
        if (GUILayout.Button("F4: Spawn Shellback")) SpawnSingle("Shellback", 3.5f);
        if (GUILayout.Button("F5: Spawn XenoSpitter")) SpawnSingle("XenoSpitter", 4.5f);
        if (GUILayout.Button("F6: BroodTender + Wounded Hugger")) SpawnHealerPair();
        if (GUILayout.Button("F7: Golem + Blocking Hugger")) SpawnGolemThrowPair();
        if (GUILayout.Button("F8: Clear Enemies")) ClearAllEnemies();
        GUILayout.EndArea();
    }

    // ------------------------------------------------------------------ Automated Self-Test

    bool ok = true;
    string evidenceDir;

    void Check(bool cond, string label)
    {
        Debug.Log((cond ? "PASS: " : "FAIL: ") + label);
        ok &= cond;
    }

    IEnumerator RunSelfTest()
    {
        evidenceDir = Environment.GetEnvironmentVariable("NTEXPEDITION_EVIDENCE_DIR");
        yield return null;
        yield return null;

        Check(prefabs.Count >= 5, $"DebugArena resolved all 5 enemy prefabs (count={prefabs.Count})");
        ClearAllEnemies();
        yield return null;

        // Place player on the room point with the longest unobstructed floor ray.
        FindBestOpenCorridor(out Vector2 testOrigin, out Vector2 openDir);
        Vector2 perpDir = new Vector2(-openDir.y, openDir.x);
        var playerBody = player != null ? player.GetComponent<Rigidbody2D>() : null;
        if (playerBody != null)
        {
            playerBody.linearVelocity = Vector2.zero;
            playerBody.position = testOrigin;
        }
        if (player != null) player.transform.position = testOrigin;
        Physics2D.SyncTransforms();
        yield return null;
        Debug.Log($"ENEMY_TEST_ORIGIN origin={testOrigin} openDir={openDir}");

        // ============================================================ 1. Weight, Knockback Resistance & Stun Pushability
        var huggerGo = SpawnEnemyAt("FleshHugger", testOrigin + openDir * 1.4f);
        var huggerMov = huggerGo.GetComponent<MobMovement>();
        var huggerBody = huggerGo.GetComponent<Rigidbody2D>();
        var golemGo = SpawnEnemyAt("FleshGolem", testOrigin + openDir * 3.5f);
        var golemMov = golemGo.GetComponent<MobMovement>();
        var golemBody = golemGo.GetComponent<Rigidbody2D>();

        Check(huggerBody.mass >= 10f && playerBody.mass <= 1.1f,
            $"Hugger mass ({huggerBody.mass:0.##}) vastly outweighs player ({playerBody.mass:0.##})");
        Check(golemBody.mass >= 50f && golemMov.Settings.knockbackResistance >= 0.7f,
            $"FleshGolem is heavy (mass={golemBody.mass:0.##}, kbRes={golemMov.Settings.knockbackResistance:0.##})");

        // Hold both still and test physical body-pushing resistance + shove impulse.
        huggerMov.HoldPosition = true;
        golemMov.HoldPosition = true;
        huggerBody.linearVelocity = Vector2.zero;
        golemBody.linearVelocity = Vector2.zero;

        // Shove comparison: Hugger gets full shove impulse, FleshGolem resists (~22%).
        huggerMov.OnShove(openDir * 4f, 0f);
        golemMov.OnShove(-openDir * 4f, 0f);
        yield return new WaitForFixedUpdate();
        float huggerShoveVel = huggerBody.linearVelocity.magnitude;
        float golemShoveVel = golemBody.linearVelocity.magnitude;
        Check(huggerShoveVel > 1.5f && golemShoveVel < huggerShoveVel * 0.4f,
            $"FleshGolem resists shove compared to Hugger (golem={golemShoveVel:0.00} vs hugger={huggerShoveVel:0.00})");

        yield return new WaitForSeconds(0.25f);
        // Body-push test: teleport player right next to Hugger and push along openDir for 0.35s.
        Vector2 huggerStart = huggerBody.position;
        playerBody.position = huggerStart - openDir * 0.65f;
        Physics2D.SyncTransforms();
        float pushEnd = Time.time + 0.35f;
        while (Time.time < pushEnd)
        {
            playerBody.linearVelocity = openDir * 5f;
            yield return new WaitForFixedUpdate();
        }
        playerBody.linearVelocity = Vector2.zero;
        float huggerDisplaced = Vector2.Distance(huggerStart, huggerBody.position);
        Check(huggerDisplaced < 0.35f,
            $"player pushing cannot easily shove heavy Hugger aside (displaced={huggerDisplaced:0.00}u)");

        // Stun pushability: stunned Hugger temporarily drops mass to 0.5 and restores BaseMass on recovery.
        playerBody.position = testOrigin;
        Physics2D.SyncTransforms();
        huggerMov.OnShove(openDir * 2f, 0.35f);
        yield return null;
        Check(huggerMov.isStunned && Mathf.Approximately(huggerBody.mass, 0.5f),
            $"stunned Hugger is temporarily pushable (stunned={huggerMov.isStunned}, mass={huggerBody.mass:0.##})");
        float stunDeadline = Time.time + 1.8f;
        while (huggerMov.isStunned && Time.time < stunDeadline) yield return null;
        Check(!huggerMov.isStunned && Mathf.Approximately(huggerBody.mass, huggerMov.BaseMass),
            $"Hugger mass restores after stun recovery ({huggerBody.mass:0.##} == {huggerMov.BaseMass:0.##})");

        ClearAllEnemies();
        yield return null;

        // ============================================================ 2. Flesh Golem speed & throwing blocking allies
        var golemThrowGo = SpawnEnemyAt("FleshGolem", testOrigin + openDir * 2.8f);
        var blockerHuggerGo = SpawnEnemyAt("FleshHugger", testOrigin + openDir * 1.9f);
        var gtMov = golemThrowGo.GetComponent<MobMovement>();
        var bhMov = blockerHuggerGo.GetComponent<MobMovement>();
        bhMov.HoldPosition = true;
        Check(gtMov.Settings.movementSpeed >= 1.8f && gtMov.Settings.throwsBlockingAllies,
            $"FleshGolem speed ({gtMov.Settings.movementSpeed:0.##}) and ally-throw enabled");
        float throwDeadline = Time.time + 3.0f;
        while (gtMov.AlliesThrown == 0 && Time.time < throwDeadline) yield return null;
        Check(gtMov.AlliesThrown >= 1,
            $"FleshGolem throws smaller blocking Hugger out of its path (thrown={gtMov.AlliesThrown})");
        yield return Capture("debug-arena-panel.png", 0f);

        ClearAllEnemies();
        yield return null;

        // ============================================================ 3. BroodTender healing + positioning + weak attack
        var woundedGo = SpawnEnemyAt("FleshHugger", testOrigin + openDir * 2.2f);
        var woundedMov = woundedGo.GetComponent<MobMovement>();
        var woundedHealth = woundedGo.GetComponent<Health>();
        woundedMov.HoldPosition = true;
        woundedHealth.TakeDamage(25f); // 25/50 HP
        var healerGo = SpawnEnemyAt("BroodTender", testOrigin + openDir * 3.1f);
        var healerMov = healerGo.GetComponent<MobMovement>();
        var healer = healerGo.GetComponent<MobBroodTender>();

        float healDeadline = Time.time + 4.0f;
        while (healer.HealsCast == 0 && Time.time < healDeadline) yield return null;
        yield return new WaitForSeconds(0.5f); // let orb reach hugger
        float supportDist = Vector2.Distance(healerGo.transform.position, woundedGo.transform.position);
        Check(healer.HealsCast >= 1 && healer.HealSoundsPlayed >= 1 && woundedHealth.CurrentHP > 25f,
            $"BroodTender heals wounded ally with SFX (casts={healer.HealsCast}, sfx={healer.HealSoundsPlayed}, hp={woundedHealth.CurrentHP:0.#})");
        Check(supportDist >= 1.2f && supportDist <= 4.5f,
            $"BroodTender maintains suitable distance from ally ({supportDist:0.00}u)");

        // Remove wounded allies -> BroodTender switches to weak offensive attack.
        Destroy(woundedGo);
        Physics2D.SyncTransforms();
        float weakDeadline = Time.time + 4.0f;
        while (healer.WeakAttacksFired == 0 && Time.time < weakDeadline) yield return null;
        Check(healer.WeakAttacksFired >= 1 && healer.AttackSoundsPlayed >= 1,
            $"BroodTender uses weak offensive attack when nobody needs healing (shots={healer.WeakAttacksFired}, sfx={healer.AttackSoundsPlayed})");

        ClearAllEnemies();
        yield return null;

        // ============================================================ 4. Shellback charge telegraph + audible warning + lunge
        var shellbackGo = SpawnEnemyAt("Shellback", testOrigin + openDir * 3.0f);
        var shellback = shellbackGo.GetComponent<MobShellback>();
        var shellbackMov = shellbackGo.GetComponent<MobMovement>();
        Check(shellbackMov.Settings.movementSpeed >= 2.5f && shellbackMov.Settings.attackRange >= 3.5f,
            $"Shellback tuning threatens player (speed={shellbackMov.Settings.movementSpeed:0.##}, range={shellbackMov.Settings.attackRange:0.##})");

        bool sawTelegraph = false;
        float windupDeadline = Time.time + 3.0f;
        while (Time.time < windupDeadline)
        {
            if (shellback.IsWindingUp && shellback.ChargeIndicatorVisible)
            {
                sawTelegraph = true;
                yield return Capture("shellback-telegraph.png", 0f);
                break;
            }
            yield return null;
        }
        Check(sawTelegraph && shellback.WarningSoundsPlayed >= 1,
            $"Shellback shows charge indicator and plays audible warning before lunging (indicator={sawTelegraph}, warnSfx={shellback.WarningSoundsPlayed})");

        Vector2 preLungePos = shellbackGo.transform.position;
        bool sawLunge = false;
        float lungeDeadline = Time.time + 2.0f;
        while (Time.time < lungeDeadline)
        {
            if (shellback.IsLunging) { sawLunge = true; break; }
            yield return null;
        }
        Check(sawLunge && !shellback.ChargeIndicatorVisible && shellback.LaunchSoundsPlayed >= 1,
            $"Shellback hides indicator on launch and plays launch sound (lunge={sawLunge}, launchSfx={shellback.LaunchSoundsPlayed})");
        yield return new WaitForSeconds(0.45f);
        float lungeDist = Vector2.Distance(preLungePos, shellbackGo.transform.position);
        Check(lungeDist > 1.2f, $"Shellback executes fast lunge burst ({lungeDist:0.00}u)");

        ClearAllEnemies();
        yield return null;

        // ============================================================ 5. XenoSpitter poison/acid spit sprite + SFX
        var spitterGo = SpawnEnemyAt("XenoSpitter", testOrigin + openDir * 4.2f);
        var spitter = spitterGo.GetComponent<MobRangedAttack>();
        var spitterSprite = spitter.ProjectileSprite;
        Check(spitterSprite != null && spitterSprite.texture != null
            && spitterSprite.texture.name.IndexOf("xeno_toxic", StringComparison.OrdinalIgnoreCase) >= 0
            && spitterSprite.texture.width == 32 && spitterSprite.texture.height == 32
            && Mathf.Approximately(spitterSprite.pixelsPerUnit, 32f)
            && spitterSprite.texture.filterMode == FilterMode.Point
            && spitterSprite.texture.mipmapCount == 1,
            $"XenoSpitter uses Frontier xeno_toxic spit sprite (32px, 32 PPU, point, no mips; got {spitterSprite?.texture?.name})");

        bool capturedSpit = false;
        float spitDeadline = Time.time + 3.5f;
        while (Time.time < spitDeadline)
        {
            if (spitter.FireSoundsPlayed >= 1)
            {
                yield return null;
                yield return Capture("xenospitter-spit.png", 0f);
                capturedSpit = true;
                break;
            }
            yield return null;
        }
        Check(capturedSpit && spitter.FireSoundsPlayed >= 1,
            $"XenoSpitter fires spit projectile and plays spit SFX (fireSfx={spitter.FireSoundsPlayed})");

        ClearAllEnemies();
        Debug.Log(ok ? "ENEMY_BEHAVIOR_PASS" : "ENEMY_BEHAVIOR_FAIL");
        Application.Quit(ok ? 0 : 1);
    }

    void FindBestOpenCorridor(out Vector2 bestOrigin, out Vector2 bestDir)
    {
        var candidates = new List<Vector2>();
        if (player != null) candidates.Add(player.transform.position);
        foreach (var pt in FindObjectsByType<EnemySpawnPoint>(FindObjectsSortMode.None))
            if (pt != null) candidates.Add(pt.transform.position);
        candidates.Add(Vector2.zero);

        bestOrigin = player != null ? (Vector2)player.transform.position : Vector2.zero;
        bestDir = Vector2.left;
        float bestClear = -1f;

        foreach (var c in candidates)
        {
            if (floorMap != null && !floorMap.HasTile(floorMap.WorldToCell(c))) continue;
            for (int a = 0; a < 16; a++)
            {
                float rad = a * (Mathf.PI * 2f / 16f);
                Vector2 dir = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
                float maxDist = 0f;
                for (float d = 0.5f; d <= 6.0f; d += 0.5f)
                {
                    Vector2 p = c + dir * d;
                    if (!IsFloorClear(c, p)) break;
                    maxDist = d;
                }
                if (maxDist > bestClear)
                {
                    bestClear = maxDist;
                    bestOrigin = c;
                    bestDir = dir;
                }
            }
        }
    }

    IEnumerator Capture(string fileName, float delay)
    {
        if (delay > 0f) yield return new WaitForSecondsRealtime(delay);
        if (string.IsNullOrEmpty(evidenceDir)) yield break;
        Directory.CreateDirectory(evidenceDir);
        ScreenCapture.CaptureScreenshot(Path.Combine(evidenceDir, fileName));
        yield return new WaitForEndOfFrame();
    }
}
