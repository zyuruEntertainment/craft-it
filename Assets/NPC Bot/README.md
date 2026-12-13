# NPC Bot System

Modular NavMesh-driven NPC bots for Unity 6. Scripts live in `Scripts/`; the
Animator generator lives in `Editor/`.

## Behavior

- No patrol points and no routine player chasing.
- NPCs wander randomly around their spawn/home area.
- Every 3-6 seconds there is a 35% chance to run toward the nearest other NPC
  (tag `npc`, discovered through `NpcRegistry`) for 4-8 seconds and punch it.
- NPCs jump randomly every 5-12 seconds (also on NavMesh Off-Mesh Links).
- If another NPC hits an NPC, the victim reacts 50/50: fights back or flees.
  Dead NPCs play the `Died` clip, remain as a corpse for 3 seconds, then are
  destroyed. The registry skips dead NPCs.
- If a player (`Player` tag) hits an NPC first, the NPC turns and punches back
  only while the player is close. There is no pursuit.
- Player attack: add `PlayerAttack`, left-click in first-person aims with the
  crosshair (15 damage, 3 m, 0.5 s cooldown). Left-click in top-down is for grid placement.

## First-time setup

1. **Generate the Animator assets:** menu `Tools > NPC Bot > Generate Animator Controller`.
   This copies the five clips from `Assets/Mdels/models_characters.glb` into
   `Animations/` (adding `OnAttackHit`, `OnAttackEnd`, `OnJumpEnd` events) and
   creates `Animators/BotAnimatorController.controller`. Re-run after changing
   the source model.
2. **Bake a NavMesh:** add `GameObject > AI > NavMesh Surface` to the ground,
   set `Collect Objects = All`, then press **Bake** in its Inspector.
3. **Create the NPC:** instantiate `models_characters.glb`, add `NavMeshAgent`
   and `BotAI`. `BotAI` auto-requires Animator, BotAnimationController,
   BotCombat, BotPatrol and Damageable. Assign `BotAnimatorController` to the
   Animator and keep **Apply Root Motion off**.
4. **Tag NPCs** as `npc`. Tag the player as `Player`.
5. **Player HP:** add `Damageable` to the player. Assign your own UI `Slider`
   to the **Health Slider** field if you want a health bar; nothing is created
   automatically. Set the Slider `Interactable = off`.

The `Speed` parameter uses 0 = Idle, 1 = Walk, 2 = Run in the blend tree.
`BotAI` maps real speed onto those thresholds, so walk/run speeds can differ
per NPC without changing the Animator.

No legacy `Input` calls are used, so this works alongside the new Input System.
