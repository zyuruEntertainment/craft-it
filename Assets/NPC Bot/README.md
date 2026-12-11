# NPC Bot System

Modular NavMesh-driven NPC bots for Unity 6. Scripts live in `Scripts/`; the
Animator generator lives in `Editor/`.

## First-time setup

1. **Generate the Animator assets:** menu `Tools > NPC Bot > Generate Animator Controller`.
   This copies the five clips from `Assets/Mdels/models_characters.glb` into
   `Animations/` (adding `OnAttackHit`, `OnAttackEnd`, `OnJumpEnd` events) and
   creates `Animators/BotAnimatorController.controller`. Re-run after changing
   the source model.
2. **Bake a NavMesh:** `Window > AI > Navigation`, mark the ground `Static`,
   bake an Agent of radius ~0.5 / height 2.
3. **Create the NPC:** instantiate `models_characters.glb`, add `NavMeshAgent`
   plus the five bot scripts (`BotAI` auto-requires them). In the Animator
   component assign `BotAnimatorController` and make sure **Apply Root Motion
   is off**.
4. **Wire references:** drag the Player into `BotAI > Target`, the NavMeshAgent
   and sibling components into `BotAI > Component References`, and add patrol
   point transforms to `BotPatrol`.
5. **Player damage:** add `Damageable` to the player (or any `IDamageable`
   implementation). Wire its UnityEvents for HUD/death.

The `Speed` parameter uses 0 = Idle, 1 = Walk, 2 = Run in the blend tree.
`BotAI` maps real speed onto those thresholds, so walk/run speeds can differ
per NPC without changing the Animator.

No legacy `Input` calls are used, so this works alongside the new Input System.
