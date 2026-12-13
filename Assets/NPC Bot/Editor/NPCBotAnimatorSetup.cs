#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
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

        [MenuItem("Tools/NPC Bot/Check Animation Paths On Selected")]
        public static void CheckAnimationPaths()
        {
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                AnimationFolder + "/Bot_Dead.anim");

            if (clip == null)
            {
                Debug.LogError("NPC Bot: Bot_Dead.anim not found.");
                return;
            }

            EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
            GameObject[] selected = Selection.gameObjects;

            if (selected.Length == 0)
            {
                Debug.LogWarning("NPC Bot: select the NPC GameObject(s) first.");
                return;
            }

            for (int i = 0; i < selected.Length; i++)
            {
                Animator animator = selected[i].GetComponentInChildren<Animator>();
                if (animator == null)
                {
                    Debug.LogWarning($"NPC Bot: no Animator under '{selected[i].name}'.");
                    continue;
                }

                int missing = 0;
                string firstMissing = string.Empty;

                for (int b = 0; b < bindings.Length; b++)
                {
                    string path = bindings[b].path;
                    if (animator.transform.Find(path) == null)
                    {
                        missing++;
                        if (string.IsNullOrEmpty(firstMissing))
                            firstMissing = path;
                    }
                }

                Debug.Log(
                    $"NPC Bot path check '{selected[i].name}': {bindings.Length - missing}/{bindings.Length} " +
                    $"curves resolved. Missing example: {firstMissing}");
            }
        }

        [MenuItem("Tools/NPC Bot/Fix Avatar On Selected")]
        public static void FixAvatarOnSelected()
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(ModelPath);
            Avatar avatar = null;

            if (assets != null)
            {
                for (int i = 0; i < assets.Length; i++)
                {
                    if (assets[i] is Avatar found)
                    {
                        avatar = found;
                        break;
                    }
                }
            }

            if (avatar == null)
            {
                Debug.LogError($"NPC Bot: no Avatar found inside '{ModelPath}'.");
                return;
            }

            GameObject[] selected = Selection.gameObjects;
            if (selected.Length == 0)
            {
                Debug.LogWarning("NPC Bot: select the NPC GameObject(s) first.");
                return;
            }

            int fixedCount = 0;
            for (int i = 0; i < selected.Length; i++)
            {
                Animator animator = selected[i].GetComponentInChildren<Animator>();
                if (animator == null)
                    continue;

                SerializedObject serialized = new SerializedObject(animator);
                SerializedProperty property = serialized.FindProperty("m_Avatar");
                if (property == null)
                    continue;

                property.objectReferenceValue = avatar;
                serialized.ApplyModifiedProperties();
                EditorUtility.SetDirty(animator);
                fixedCount++;
            }

            Debug.Log($"NPC Bot: assigned Avatar '{avatar.name}' to {fixedCount} Animator(s).");
        }

        [MenuItem("Tools/NPC Bot/Generate Animator Controller")]
        public static void Generate()
        {
            Dictionary<string, AnimationClip> sourceClips = LoadSourceClips();
            if (sourceClips == null)
                return;

            string[] required = { "Idle", "Walk", "Run", "Jump", "Attack", "Died" };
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
            float deathLength = sourceClips["Died"].length;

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

            AnimationClip death = CopyClip(sourceClips["Died"], "Bot_Dead", false, new[]
            {
                new AnimationEvent
                {
                    time = Mathf.Max(0f, deathLength - 0.03f),
                    functionName = nameof(BotAI.OnDeathEnd),
                    messageOptions = SendMessageOptions.DontRequireReceiver
                }
            });

            if (idle == null || walk == null || run == null || jump == null || attack == null || death == null)
            {
                Debug.LogError("NPC Bot: failed to create the working animation clips.");
                return;
            }

            // Preserve the GUID so scenes/prefabs keep their controller reference.
            string oldGuid = ReadGuid(ControllerPath + ".meta");

            AnimatorController existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (existing != null)
                AssetDatabase.DeleteAsset(ControllerPath);

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);

            if (!string.IsNullOrEmpty(oldGuid))
            {
                WriteGuid(ControllerPath + ".meta", oldGuid);
                AssetDatabase.ImportAsset(ControllerPath, ImportAssetOptions.ForceUpdate);
            }
            controller.AddParameter(BotAnimationController.SpeedParameter, AnimatorControllerParameterType.Float);
            controller.AddParameter(BotAnimationController.AttackTrigger, AnimatorControllerParameterType.Trigger);
            controller.AddParameter(BotAnimationController.JumpTrigger, AnimatorControllerParameterType.Trigger);
            controller.AddParameter(BotAnimationController.DeathTrigger, AnimatorControllerParameterType.Trigger);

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

            // Death is terminal: no transition out of this state.
            AnimatorState deathState = machine.AddState("Death", new Vector3(600f, 360f, 0f));
            deathState.motion = death;

            machine.defaultState = locomotion;

            // Death is first so it wins over attack/jump in the same frame.
            AnimatorStateTransition toDeath = machine.AddAnyStateTransition(deathState);
            toDeath.hasExitTime = false;
            toDeath.duration = 0.1f;
            toDeath.canTransitionToSelf = false;
            toDeath.AddCondition(AnimatorConditionMode.If, 0f, BotAnimationController.DeathTrigger);

            // Jump is listed next so it wins if both remaining triggers arrive
            // in one frame. BotAI/BotCombat also avoid that overlap.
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
            EditorUtility.SetDirty(death);
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"NPC Bot: generated '{ControllerPath}' with Idle/Walk/Run/Jump/Punch/Dead and animation events.", controller);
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
            else
            {
                // The source model may have been edited/reimported. Always
                // refresh curves so bone paths match the current hierarchy.
                ClearCurves(clip);
                CopyCurves(source, clip);
            }

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = loop;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            if (events != null)
                AnimationUtility.SetAnimationEvents(clip, events);

            EditorUtility.SetDirty(clip);
            return clip;
        }

        private static void ClearCurves(AnimationClip clip)
        {
            EditorCurveBinding[] curves = AnimationUtility.GetCurveBindings(clip);
            for (int i = 0; i < curves.Length; i++)
                AnimationUtility.SetEditorCurve(clip, curves[i], null);

            EditorCurveBinding[] objectCurves = AnimationUtility.GetObjectReferenceCurveBindings(clip);
            for (int i = 0; i < objectCurves.Length; i++)
                AnimationUtility.SetObjectReferenceCurve(clip, objectCurves[i], null);
        }

        private static void CopyCurves(AnimationClip source, AnimationClip target)
        {
            EditorCurveBinding[] curves = AnimationUtility.GetCurveBindings(source);
            for (int i = 0; i < curves.Length; i++)
                AnimationUtility.SetEditorCurve(target, curves[i], AnimationUtility.GetEditorCurve(source, curves[i]));

            EditorCurveBinding[] objectCurves = AnimationUtility.GetObjectReferenceCurveBindings(source);
            for (int i = 0; i < objectCurves.Length; i++)
            {
                AnimationUtility.SetObjectReferenceCurve(
                    target, objectCurves[i], AnimationUtility.GetObjectReferenceCurve(source, objectCurves[i]));
            }
        }

        private static string ReadGuid(string metaPath)
        {
            if (!File.Exists(metaPath))
                return string.Empty;

            string[] lines = File.ReadAllLines(metaPath);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("guid: ", StringComparison.Ordinal))
                    return lines[i].Substring(6).Trim();
            }

            return string.Empty;
        }

        private static void WriteGuid(string metaPath, string guid)
        {
            if (!File.Exists(metaPath))
                return;

            string[] lines = File.ReadAllLines(metaPath);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("guid: ", StringComparison.Ordinal))
                    lines[i] = "guid: " + guid;
            }

            File.WriteAllLines(metaPath, lines);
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
