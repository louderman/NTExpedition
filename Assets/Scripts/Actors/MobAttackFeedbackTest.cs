using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;

// Opt-in executable self-test for mob attack feedback (kanban t_87ffd067).
// Gated on --mob-feedback-self-test so it never runs in normal play.
//
// It drives the real production chain
//   MobAttackFeedback -> MobContactDamage -> IntGameEvent.Raise -> IntGameEventListener.Response
//   -> ExpeditionerStateController.ApplyDamage -> Health.TakeDamage
// so the numbers asserted below are damage that actually travelled the shipping path.
//
// FIXTURE, stated plainly (a fixture that props up a green run is an overclaim):
//   * The mob and the "player" are built at runtime, not taken from the map, so contact, separation and
//     timing are reproducible. That does NOT prove the prefabs and scenes are wired: that half is proven
//     by Assets/Editor/MobAttackFeedbackVerification.cs (batchmode asset gate, which counts the wired
//     mobs) and by the two frames captured here.
//   * The mob is held with MobMovement.HoldPosition so pathing cannot drift the fixture. Pathing is not
//     part of this card and nothing here touches it; the mob's speed/HP are asserted unchanged.
//   * The fixture mob has no audio clips, so the sound counters prove the cue was *requested* once per
//     connecting strike and not at all on a miss. Clip assignment on real mobs is the asset gate's job.
public class MobAttackFeedbackTest : MonoBehaviour
{
    const string Flag = "--mob-feedback-self-test";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), Flag) < 0) return;
        var host = new GameObject("Mob feedback self-test");
        UnityEngine.Object.DontDestroyOnLoad(host);
        host.AddComponent<MobAttackFeedbackTest>();
    }

    GameObject mob;
    GameObject target;
    GameObject spriteChild;
    SpriteRenderer mobSprite;
    Health mobHealth;
    Health targetHealth;
    MobMovement movement;
    MobContactDamage contact;
    MobAttackFeedback feedback;
    IntGameEvent channel;
    RaisingCounter counter;
    Camera testCamera;
    Vector3 restingLocalPosition;
    Vector3 restingLocalScale;
    bool ok = true;
    string evidenceDirectory;

    // Independent counter on the same channel: proves exactly how many damage raises happened,
    // separately from what the listener component happened to do with them.
    class RaisingCounter : IGameEventListener<int>
    {
        public int Count;
        public int Total;
        public void OnEventRaised(int data) { Count++; Total += data; }
    }

    IEnumerator Start()
    {
        evidenceDirectory = Environment.GetEnvironmentVariable("NTEXPEDITION_EVIDENCE_DIR");
        yield return null;

        BuildFixture();
        yield return null;
        yield return new WaitForFixedUpdate();
        yield return null;

        // BuildFixture ran inside Start(), so MobMovement.Start() has already fired and re-targeted the
        // scene's real player. Re-assert the fixture target and hold AFTER that, or the mob chases the
        // actual player across the map and never touches the fixture.
        movement.SetTarget(target);
        movement.HoldPosition = true;
        Vector3 origin = mob.transform.position;
        target.transform.position = origin + new Vector3(0f, -.75f, 0f);
        Physics2D.SyncTransforms();

        Check(feedback != null && contact != null && movement != null && targetHealth != null,
            "fixture carries the real MobMovement/Health/MobContactDamage/MobAttackFeedback set");
        Check(movement.HoldPosition && movement.CanAct,
            "fixture mob can act and is held in place (pathing deliberately not under test)");
        Check(contact.Damage == 10 && Mathf.Approximately(contact.Interval, 1f),
            $"mob damage stats unchanged: damage {contact.Damage}, interval {contact.Interval:0.##}s");
        Check(Mathf.Approximately(movement.moveSpeed, .6f),
            $"mob move speed unchanged from the prefab value ({movement.moveSpeed:0.##})");

        // ------------------------------------------------------------- 1. telegraph, no damage yet
        float baselineHp = targetHealth.CurrentHP;
        bool sawWindup = false;
        float deadline = Time.time + 3f;
        while (Time.time < deadline)
        {
            if (feedback.Phase == MobAttackFeedback.AttackPhase.Windup) { sawWindup = true; break; }
            yield return null;
        }
        Check(sawWindup, "contact starts a wind-up (telegraph) phase");
        Check(feedback.TelegraphVisible, "the wind-up reports itself as visible while it runs");
        bool spriteMoved = Vector3.Distance(spriteChild.transform.localPosition, restingLocalPosition) > .005f;
        bool spriteSquashed = Vector3.Distance(spriteChild.transform.localScale, restingLocalScale) > .005f;
        Check(spriteMoved && spriteSquashed,
            "the telegraph pulls the sprite back and squashes it away from its resting pose");
        Check(counter.Count == 0 && Mathf.Approximately(targetHealth.CurrentHP, baselineHp),
            "the wind-up on its own raises nothing and deals no damage");
        if (testCamera != null) yield return Capture("mob-attack-windup.png", 0f);
        Check(CaptureExists("mob-attack-windup.png"), "captured the mob wind-up frame");

        // ------------------------------------------------------------- 2. one hit, at the strike
        deadline = Time.time + 3f;
        while (feedback.Phase != MobAttackFeedback.AttackPhase.Strike && Time.time < deadline) yield return null;
        Check(feedback.Phase == MobAttackFeedback.AttackPhase.Strike, "the wind-up ends in a strike phase");
        // Capture a hair later, on the forward-leg peak: the shot has to show the lunge, not the frame
        // before it began.
        if (testCamera != null) yield return Capture("mob-attack-lunge.png", .06f);
        Check(CaptureExists("mob-attack-lunge.png"), "captured the mob lunge frame");

        deadline = Time.time + 3f;
        while (feedback.HitsLanded == 0 && Mathf.Approximately(targetHealth.CurrentHP, baselineHp) &&
            Time.time < deadline) yield return null;
        Check(feedback.HitsLanded == 1, "one strike lands once");
        Check(counter.Count == 1, $"one strike raises the player-damage channel exactly once (raised {counter.Count})");
        Check(counter.Total == 10, $"the strike deals the mob's existing 10 damage (total {counter.Total})");
        Check(Mathf.Approximately(targetHealth.CurrentHP, baselineHp - 10f),
            $"the player loses exactly one hit through the real listener path ({baselineHp:0.#} -> {targetHealth.CurrentHP:0.#})");
        Check(feedback.LastLungeTravel >= .25f,
            $"the strike translates the sprite like the player's punch (~0.3 u): {feedback.LastLungeTravel:0.###} u");
        Check(feedback.ImpactSoundsPlayed == 1,
            $"the impact cue is requested once for a connecting strike (requested {feedback.ImpactSoundsPlayed})");
        Check(feedback.SwingSoundsPlayed == 1,
            $"the swing cue is requested once per attack (requested {feedback.SwingSoundsPlayed})");

        // ------------------------------------------------------------- 3. cooldown blocks duplicates
        int strikesAtFirstHit = feedback.StrikesStarted;
        int raisesAtFirstHit = counter.Count;
        yield return new WaitForSeconds(.4f);
        Check(feedback.StrikesStarted == strikesAtFirstHit,
            "the recovery beat starts no second strike inside the mob's 1 s interval");
        Check(counter.Count == raisesAtFirstHit,
            "remaining in contact during the recovery beat deals no duplicate damage");

        // ------------------------------------------------------------- 4. the interval still paces hits
        float nextHitDeadline = Time.time + 2.5f;
        while (feedback.HitsLanded < 2 && Time.time < nextHitDeadline) yield return null;
        Check(feedback.HitsLanded == 2 && counter.Count == 2,
            "the next strike lands after the existing contact interval, still once per strike");
        Check(counter.Total == 20, $"two strikes cost exactly two 10-damage hits (total {counter.Total})");

        // ------------------------------------------------------------- 5. misses deal nothing
        // Wait for the recovery beat to end so a fresh attack can begin.
        float idleDeadline = Time.time + 3f;
        while (feedback.Phase != MobAttackFeedback.AttackPhase.Idle && Time.time < idleDeadline) yield return null;
        int hitsBeforeBreak = feedback.HitsLanded;
        int raisesBeforeBreak = counter.Count;
        int abortedBefore = feedback.WindupsAborted;
        // A strike is only legal while overlapping, so the target has to be in reach for the wind-up to
        // start; it is then pulled out mid wind-up, which is the genuine "miss" case.
        float breakDeadline = Time.time + 3f;
        while (feedback.Phase != MobAttackFeedback.AttackPhase.Windup && Time.time < breakDeadline) yield return null;
        bool brokeContact = feedback.Phase == MobAttackFeedback.AttackPhase.Windup;
        if (brokeContact)
        {
            MoveTargetAway();
            yield return new WaitForSeconds(.8f);
            Check(feedback.WindupsAborted == abortedBefore + 1,
                "a target that leaves during the wind-up aborts the attack");
            Check(feedback.HitsLanded == hitsBeforeBreak && counter.Count == raisesBeforeBreak,
                "the aborted attack raises no damage (a miss deals nothing)");
        }
        else
        {
            Check(false, "fixture could not reach a wind-up to break contact");
        }
        Check(Vector3.Distance(spriteChild.transform.localPosition, restingLocalPosition) < .001f,
            "an aborted wind-up still restores the sprite to its resting position");

        // ------------------------------------------------------------- 6. no contact, no attack
        int strikesBeforeIdle = feedback.StrikesStarted;
        yield return new WaitForSeconds(1.4f);
        Check(feedback.StrikesStarted == strikesBeforeIdle,
            "with the target out of reach no attack begins at all");
        Check(counter.Count == raisesBeforeBreak, "a mob that is not touching the player deals nothing");

        // ------------------------------------------------------------- 7. clean state afterwards
        Check(Vector3.Distance(spriteChild.transform.localScale, restingLocalScale) < .001f,
            "the sprite scale returns exactly to its resting value");
        Check(feedback.Phase == MobAttackFeedback.AttackPhase.Idle,
            "the attack ends idle, ready for the next contact");
        Check(mobHealth.CurrentHP > 0f && !movement.isStunned,
            "the mob stays alive and un-stunned: its own state was not repurposed");

        Debug.Log(ok ? "MOB_FEEDBACK_PASS" : "MOB_FEEDBACK_FAIL");
        Debug.Log($"MOB_FEEDBACK_TOTALS strikes={feedback.StrikesStarted} hits={feedback.HitsLanded} " +
            $"misses={feedback.Misses} aborted={feedback.WindupsAborted} raises={counter.Count} " +
            $"damage={counter.Total} hp={targetHealth.CurrentHP:0.#}");
        Application.Quit(ok ? 0 : 1);
    }

    void BuildFixture()
    {
        // ---------------------------------------------------------------- mob
        mob = new GameObject("Mob feedback fixture");
        mob.transform.position = new Vector3(200f, 200f, 0f);
        spriteChild = new GameObject("Mob sprite");
        spriteChild.transform.SetParent(mob.transform, false);
        mobSprite = spriteChild.AddComponent<SpriteRenderer>();
        mobSprite.sprite = SquareSprite();
        mobSprite.sortingOrder = 20;
        var mobBody = mob.AddComponent<Rigidbody2D>();
        mobBody.gravityScale = 0f;
        mobBody.freezeRotation = true;
        mobBody.mass = .3f;
        var mobCollider = mob.AddComponent<BoxCollider2D>();
        mobCollider.size = new Vector2(.6f, .6f);
        mobHealth = mob.AddComponent<Health>();
        JsonUtility.FromJsonOverwrite("{\"maxHP\":1000}", mobHealth);
        // Awake has already run by the time AddComponent returns, so currentHP was set from the old
        // maxHP (0). Restore it from the overwritten maxHP through the real API.
        mobHealth.ResetToFull();
        movement = mob.AddComponent<MobMovement>();
        movement.moveSpeed = .6f;
        SetPrivate(movement, "mobRenderer", mobSprite);
        SetPrivate(movement, "mobBody", mobBody);
        SetPrivate(movement, "directionless", true);
        contact = mob.AddComponent<MobContactDamage>();

        // Each fixture gets its own channel, so a raise here cannot leak into the real player's damage.
        channel = ScriptableObject.CreateInstance<IntGameEvent>();
        counter = new RaisingCounter();
        channel.RegisterListener(counter);
        SetPrivate(contact, "onPlayerDamaged", channel);

        // ---------------------------------------------------------------- "player"
        // Built inactive so IntGameEventListener.OnEnable registers with the channel after Event and
        // Response are assigned - the same ordering the shipped prefabs rely on.
        target = new GameObject("Player fixture");
        target.SetActive(false);
        target.transform.position = mob.transform.position + new Vector3(0f, -.75f, 0f);
        var targetBody = target.AddComponent<Rigidbody2D>();
        targetBody.bodyType = RigidbodyType2D.Kinematic;
        var targetCollider = target.AddComponent<BoxCollider2D>();
        targetCollider.size = new Vector2(.6f, 1f);
        targetHealth = target.AddComponent<Health>();
        JsonUtility.FromJsonOverwrite("{\"maxHP\":1000}", targetHealth);
        targetHealth.ResetToFull();   // same AddComponent-before-overwrite ordering as the mob
        var actor = target.AddComponent<ExpeditionerStateController>();
        var listener = target.AddComponent<IntGameEventListener>();
        listener.Event = channel;
        listener.Response = new UnityEvent<int>();
        listener.Response.AddListener(actor.ApplyDamage);
        target.SetActive(true);
        Physics2D.SyncTransforms();

        SetPrivate(movement, "protagObject", target);
        movement.HoldPosition = true;

        // Added last so its Awake sees the finished hierarchy.
        feedback = mob.AddComponent<MobAttackFeedback>();
        restingLocalPosition = spriteChild.transform.localPosition;
        restingLocalScale = spriteChild.transform.localScale;

        BuildCamera();
        Physics2D.SyncTransforms();
    }

    void BuildCamera()
    {
        // A dedicated orthographic camera so the captures frame the fixture instead of the map. It draws
        // at the highest depth and is destroyed with the run.
        testCamera = new GameObject("Mob feedback test camera").AddComponent<Camera>();
        testCamera.orthographic = true;
        testCamera.orthographicSize = 2.5f;
        testCamera.clearFlags = CameraClearFlags.SolidColor;
        testCamera.backgroundColor = new Color(.07f, .07f, .1f);
        testCamera.depth = 100f;
        // Centred exactly on the mob root, so "at rest" is the frame centre and any pull-back or lunge
        // reads as a displacement from it rather than as camera framing.
        testCamera.transform.position = new Vector3(200f, 200f, -10f);
        UnityEngine.Object.DontDestroyOnLoad(testCamera.gameObject);
    }

    void MoveTargetAway()
    {
        target.transform.position = mob.transform.position + new Vector3(6f, 0f, 0f);
        Physics2D.SyncTransforms();
    }

    static Sprite SquareSprite()
    {
        // A flat 8x8 sprite: enough to read the lunge in a capture, no imported art involved.
        var texture = new Texture2D(8, 8, TextureFormat.RGBA32, false);
        var pixels = new Color32[64];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(226, 214, 196, 255);
        texture.SetPixels32(pixels);
        texture.filterMode = FilterMode.Point;
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, 8, 8), new Vector2(.5f, .5f), 8f);
    }

    static void SetPrivate(object targetObject, string fieldName, object value)
    {
        var type = targetObject.GetType();
        while (type != null)
        {
            var field = type.GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic |
                BindingFlags.Public);
            if (field != null) { field.SetValue(targetObject, value); return; }
            type = type.BaseType;
        }
        Debug.LogError($"self-test could not set {fieldName} on {targetObject.GetType().Name}");
    }

    IEnumerator Capture(string fileName, float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        if (string.IsNullOrEmpty(evidenceDirectory)) yield break;
        Directory.CreateDirectory(evidenceDirectory);
        ScreenCapture.CaptureScreenshot(Path.Combine(evidenceDirectory, fileName));
        yield return new WaitForEndOfFrame();
    }

    bool CaptureExists(string fileName)
    {
        return !string.IsNullOrEmpty(evidenceDirectory) && File.Exists(Path.Combine(evidenceDirectory, fileName));
    }

    void Check(bool result, string name)
    {
        Debug.Log((result ? "PASS: " : "FAIL: ") + name);
        ok &= result;
    }
}
