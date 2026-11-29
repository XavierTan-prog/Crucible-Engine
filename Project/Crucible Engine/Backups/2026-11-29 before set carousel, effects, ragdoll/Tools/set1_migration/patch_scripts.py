import sys, os
root = sys.argv[1]; S = os.path.join(root, 'Assets', 'Scripts')
def patch(rel, pairs):
    p = os.path.join(S, rel); raw = open(p, encoding='utf-8', newline='').read()
    crlf = '\r\n' in raw; s = raw.replace('\r\n', '\n')
    for a, b in pairs:
        if b in s: continue                           # already applied
        assert s.count(a) == 1, (rel, s.count(a), a[:70])
        s = s.replace(a, b)
    out = s.replace('\n', '\r\n') if crlf else s
    if out != raw: open(p, 'w', encoding='utf-8', newline='').write(out); print('patched', rel)
    else: print('unchanged', rel)

patch('Player/MechLoadout.cs', [
 ('    public enum MechAbilityKind { None, DamageAmp, Heal, Jump }',
  '    /// Spin (Spinner torso): for AbilityDuration every weapon attacks as fast as it can (MechBodyAnimation.cs).\n'
  '    public enum MechAbilityKind { None, DamageAmp, Heal, Jump, Spin }'),
 ('new MechPartDef { Id = "sword", Name = "SWORD",', 'new MechPartDef { Id = "sword", Name = "CRYSTAL SWORD",'),
 ('new MechPartDef { Id = "mace", Name = "MACE",', 'new MechPartDef { Id = "mace", Name = "CRYSTAL MACE",'),
 ('new MechPartDef { Id = "large_crossbow", Name = "LARGE CROSSBOW",', 'new MechPartDef { Id = "large_crossbow", Name = "SNIPER",'),
 ('            new MechPartDef { Id = "golem_legs", Name = "GOLEM LEGS",',
  '            // Set 1 Spinner torso (TORSO_Spinner). Its model and sockets come from a rig prefab: TorsoSlot.gameTorso.\n'
  '            new MechPartDef { Id = "spinner_torso", Name = "SPINNER TORSO", Kind = MechPartKind.Torso, Health = 150f, AbilityCooldown = 20f,\n'
  '                              Ability = MechAbilityKind.Spin, AbilityDuration = 4f },\n'
  '            new MechPartDef { Id = "golem_legs", Name = "GOLEM LEGS",'),
])
patch('Player/PartSwapWindow.cs', [
 ('                case MechAbilityKind.Jump:      return "Jump";', '                case MechAbilityKind.Jump:      return "Jump";\n                case MechAbilityKind.Spin:      return "Spin";'),
 ('                case MechAbilityKind.Jump:      return Num(def.AbilityPower) + " golem";', '                case MechAbilityKind.Jump:      return Num(def.AbilityPower) + " golem";\n                case MechAbilityKind.Spin:      return Num(def.AbilityDuration) + " s";'),
 ('                case "golem_torso": return hud.abilityIconTorso;', '                case "golem_torso": return hud.abilityIconTorso;\n                case "spinner_torso": return hud.abilityIconTorso;'),
])
patch('Player/MechHud.cs', [
 ('                case "golem_torso": return abilityIconTorso;', '                case "golem_torso": return abilityIconTorso;\n                case "spinner_torso": return abilityIconTorso;'),
])
patch('MainMenu/TorsoSlot.cs', [
 ('        public string partId = "golem_torso";   // a MechLoadout part id (MechPartKind.Torso)',
  '        public string partId = "golem_torso";   // a MechLoadout part id (MechPartKind.Torso)\n'
  '        // A torso with its own sockets (the Spinner): the rig MechPlayer spawns on the legs in place of\n'
  '        // its authored torso - the torso model with its "Mount ..." children. Empty: the authored torso stays.\n'
  '        public Prefab gameTorso;'),
])
patch('MainMenu/TorsoSelector.cs', [
 ('        public static Color ChosenTint = Color.White;', '        public static Color ChosenTint = Color.White;\n        public static Prefab ChosenGameTorso;     // the slot\'s own rig (TorsoSlot.gameTorso), or null'),
 ('            ChosenTint = TintOf(slot);', '            ChosenTint = TintOf(slot);\n            ChosenGameTorso = info != null ? info.gameTorso : null;'),
])
patch('Player/MechPlayer.cs', [
 ('            loadoutBuilt = true;\n            for (int s = 0; s < SocketCount; s++)\n            {\n                var socket = (MechSocket)s;\n                mounts[s] = Entity.FindChild(MountName(socket));\n                MechPart part = mounts[s] != null ? FirstPartUnder(mounts[s]) : null;\n',
  '            loadoutBuilt = true;\n            InstallTorsoRig();   // a torso with its own sockets (the Spinner): MechBodyAnimation.cs\n            for (int s = 0; s < SocketCount; s++)\n            {\n                var socket = (MechSocket)s;\n                Entity authored = AuthoredMount(socket);\n                mounts[s] = RigMount(socket, authored);\n                MechPart part = authored != null ? FirstPartUnder(authored) : null;\n                // A rig without this socket (the Spinner has one shoulder): the part that started there is put away.\n                if (part != null && mounts[s] == null) { part.Entity.SetActive(false); part = null; }\n'),
 ('            Entity torso = string.IsNullOrEmpty(torsoEntityName) ? null : Entity.FindChild(torsoEntityName);\n            MaterialParams look',
  '            Entity torso = TorsoVisual();\n            MaterialParams look'),
 ('            Entity mount = mounts[s];\n            shieldUntil[s] = 0f;',
  '            Entity mount = mounts[s];\n            if (torsoRig != null && mount == null && socket <= MechSocket.ArmR) return false;   // the rig has no such socket\n            shieldUntil[s] = 0f;'),
 ('                if (ability.Kind == MechAbilityKind.DamageAmp) PlaySound2D(damageAmpSound, damageAmpVolume);',
  '                if (ability.Kind == MechAbilityKind.DamageAmp) PlaySound2D(damageAmpSound, damageAmpVolume);\n                if (ability.Kind == MechAbilityKind.Spin) PlaySound2D(damageAmpSound, damageAmpVolume);   // no sound of its own yet'),
 ('            WeaponFired?.Invoke(weapon);\n            return true;', '            WeaponFired?.Invoke(weapon);\n            AnimateBodyAttack(weapon, mounted, now);   // MechBodyAnimation.cs\n            return true;'),
 ('            readonlyMARK', 'x') if False else ('                coolingAbilities[i] = cooling ? ability : null;\n            }\n        }', '                coolingAbilities[i] = cooling ? ability : null;\n            }\n            UpdateBodyAnimation(now);   // the Spinner\'s Spin and mace combo: MechBodyAnimation.cs\n        }'),
])
dst = os.path.join(S, 'Player', 'MechBodyAnimation.cs'); src = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'scripts', 'MechBodyAnimation.cs')
new = open(src, encoding='utf-8').read().replace('\n', '\r\n')
if not os.path.exists(dst) or open(dst, encoding='utf-8', newline='').read() != new:
    open(dst, 'w', encoding='utf-8', newline='').write(new); print('wrote Player/MechBodyAnimation.cs')
