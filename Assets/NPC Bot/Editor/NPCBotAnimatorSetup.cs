#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace NPCBot.Editor
{
    /// <summary>
    /// One-shot generator for the Animator assets. The character model already
    /// contains in-place Idle/Walk/Run/Jump/Attack clips, but imported clips are
    /// read-only sub-assets, so they are copied into writable .anim files before
    /// the animation events are injected.
    ///
    /// Run once from: Tools &gt; NPC Bot &gt; Generate Animator Controller
    /// </summary>
    public static class NPCBotAnimatorSetup
    {
        private const string ModelPath = "Assets/Mdels/models_characters.glb";
        private const string RootFolder = "Assets/NPC Bot";
        private const string AnimationFolder = RootFolder + "/Animations";
        private const string AnimatorFolder = RootFolder + "/Animators";
        private const string ControllerPath = AnimatorFolder + "/BotAnimatorController.controller";

        [MenuItem("Tools/NPC Bot/Generate Animator Controller")]
        public static void Generate()
        {
            Dictionary<string, AnimationClip> sourceClips = LoadSourceClips();
            if (sourceClips == null)
                return;

            string[] required = { "Idle", "Walk", "Run", "Jump", "Attack" };
            List<string> missing = new List<string>();
            for (int i = 0; i < required.Length; i++)
            {
                if (!sourceClips.ContainsKey(required[i]))
                    missing.Add(required[i]);
            }

            if (missing.Count > 0)
            {
                Debug.LogError(
                    $"NPC Bot: '{ModelPath}' is missing clip(s): {string.Join(", ", missing)}. " +
                    "Import the model with Mecanim animation before running this tool.",
                    AssetDatabase.LoadMainAssetAtPath(ModelPath));
                return;
            }

            EnsureFolder(RootFolder);
            EnsureFolder(AnimationFolder);
            EnsureFolder(AnimatorFolder);

            AnimationClip idle = CopyClip(sourceClips["Idle"], "Bot_Idle", true, null);
            AnimationClip walk = CopyClip(sourceClips["Walk"], "Bot_Walk", true, null);
            AnimationClip run = CopyClip(sourceClips["Run"], "Bot_Run", true, null);

            float jumpLength = sourceClips["Jump"].length;
            float attackLength = sourceClips["Attack"].length;

            AnimationClip jump = CopyClip(sourceClips["Jump"], "Bot_Jump", false, new[]
            {
                new AnimationEvent
                {
                    time = Mathf.Max(0f, jumpLength - 0.03f),
                    functionName = nameof(BotCombat.OnJumpEnd),
                    messageOptions = SendMessageOptions.DontRequireReceiver
                }
            });

            AnimationClip attack = CopyClip(sourceClips["Attack"], "Bot_Punch", false, new[]
            {
                new AnimationEvent
                {
                    // Impact frame: tweak this time in the clip if the punch
                    // contact in your model happens earlier or later.
                    time = attackLength * 0.45f,
                    functionName = nameof(BotCombat.OnAttackHit),
                    messageOptions = SendMessageOptions.DontRequireReceiver
                },
                new AnimationEvent
                {
                    time = Mathf.Max(0f, attackLength - 0.03f),
                    functionName = nameof(BotCombat.OnAttackEnd),
                    messageOptions = SendMessageOptions.DontRequireReceiver
                }
            });

            if (idle == null || walk == null || run == null || jump == null || attack == null)
            {
                Debug.LogError("NPC Bot: failed to create the working animation clips.");
                return;
            }

            AnimatorController existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (existing != null)
                AssetDatabase.DeleteAsset(ControllerPath);

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            controller.AddParameter(BotAnimationController.SpeedParameter, AnimatorControllerParameterType.Float);
            controller.AddParameter(BotAnimationController.AttackTrigger, AnimatorControllerParameterType.Trigger);
            controller.AddParameter(BotAnimationController.JumpTrigger, AnimatorControllerParameterType.Trigger);

            AnimatorStateMachine machine = controller.layers[0].stateMachine;

            AnimatorState locomotion = machine.AddState("Locomotion", new Vector3(320f, 120f, 0f));
            BlendTree blend = new BlendTree
            {
                name = "Locomotion Blend",
                blendType = BlendTreeType.Simple1D,
                blendParameter = BotAnimationController.SpeedParameter,
                useAutomaticThresholds = false,
                minThreshold = 0f,
                maxThreshold = 2f,
                hideFlags = HideFlags.HideInHierarchy
            };
            blend.AddChild(idle, 0f);
            blend.AddChild(walk, 1f);
            blend.AddChild(run, 2f);

            // A BlendTree is a sub-asset: it must be added to the controller
            // before assigning it to a state, otherwise it is not serialized.
            AssetDatabase.AddObjectToAsset(blend, controller);
            locomotion.motion = blend;

            AnimatorState attackState = machine.AddState("Attack", new Vector3(600f, 40f, 0f));
            attackState.motion = attack;

            AnimatorState jumpState = machine.AddState("Jump", new Vector3(600f, 220f, 0f));
            jumpState.motion = jump;

            machine.defaultState = locomotion;

            // Jump is listed first so it wins if both triggers arrive in one frame.
            // BotAI/BotCombat also make sure they are never raised together.
            AnimatorStateTransition toJump = machine.AddAnyStateTransition(jumpState);
            toJump.hasExitTime = false;
            toJump.duration = 0.05f;
            toJump.canTransitionToSelf = false;
            toJump.AddCondition(AnimatorConditionMode.If, 0f, BotAnimationController.JumpTrigger);

            AnimatorStateTransition toAttack = machine.AddAnyStateTransition(attackState);
            toAttack.hasExitTime = false;
            toAttack.duration = 0.08f;
            toAttack.canTransitionToSelf = false;
            toAttack.AddCondition(AnimatorConditionMode.If, 0f, BotAnimationController.AttackTrigger);

            AnimatorStateTransition fromAttack = attackState.AddTransition(locomotion);
            fromAttack.hasExitTime = true;
            fromAttack.exitTime = 0.98f;
            fromAttack.duration = 0.1f;
            fromAttack.canTransitionToSelf = false;

            AnimatorStateTransition fromJump = jumpState.AddTransition(locomotion);
            fromJump.hasExitTime = true;
            fromJump.exitTime = 0.95f;
            fromJump.duration = 0.1f;
            fromJump.canTransitionToSelf = false;

            EditorUtility.SetDirty(blend);
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"NPC Bot: generated '{ControllerPath}' with Idle/Walk/Run/Jump/Punch and animation events.", controller);
        }

        private static Dictionary<string, AnimationClip> LoadSourceClips()
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(ModelPath);
            if (assets == null || assets.Length == 0)
            {
                Debug.LogError($"NPC Bot: model not found at '{ModelPath}'.");
                return null;
            }

            Dictionary<string, AnimationClip> clips =
                new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < assets.Length; i++)
            {
                if (assets[i] is AnimationClip clip && !string.IsNullOrEmpty(clip.name))
                    clips[clip.name] = clip;
            }

            return clips;
        }

        private static AnimationClip CopyClip(
            AnimationClip source, string assetName, bool loop, AnimationEvent[] events)
        {
            string path = AnimationFolder + "/" + assetName + ".anim";
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);

            if (clip == null)
            {
                AnimationClip instance = UnityEngine.Object.Instantiate(source);
                if (instance == null)
                    return null;

                clip = instance;
                AssetDatabase.CreateAsset(clip, path);
            }

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = loop;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            if (events != null)
                AnimationUtility.SetAnimationEvents(clip, events);

            EditorUtility.SetDirty(clip);
            return clip;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;

            int separator = path.LastIndexOf('/');
            string parent = path.Substring(0, separator);
            string name = path.Substring(separator + 1);

            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }
    }
}
#endif
