"""Third round: the Dome head (Shield ability) and a rare second drop for enemies."""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
root = sys.argv[1]; S = os.path.join(root, 'Assets', 'Scripts'); HERE = os.path.dirname(os.path.abspath(__file__))
def patch(rel, pairs):
    p = os.path.join(S, rel); raw = open(p, encoding='utf-8', newline='').read()
    crlf = '\r\n' in raw; s = raw.replace('\r\n', '\n')
    for a, b in pairs:
        if b in s: continue
        assert s.count(a) == 1, (rel, s.count(a), a[:70])
        s = s.replace(a, b)
    out = s.replace('\n', '\r\n') if crlf else s
    print(('patched ' if out != raw else 'unchanged ') + rel)
    if out != raw: open(p, 'w', encoding='utf-8', newline='').write(out)
def install(name):
    dst = os.path.join(S, 'Player', name); new = open(os.path.join(HERE, 'scripts', name), encoding='utf-8').read().replace('\r\n', '\n').replace('\n', '\r\n')
    same = os.path.exists(dst) and open(dst, encoding='utf-8', newline='').read() == new
    print(('unchanged' if same else 'wrote') + ' Player/' + name)
    if not same: open(dst, 'w', encoding='utf-8', newline='').write(new)

patch('Player/MechLoadout.cs', [
 ('    public enum MechAbilityKind { None, DamageAmp, Heal, Jump, Spin }',
  '    /// Shield (Dome head): no damage gets through for AbilityDuration (MechWeaponEffects.cs: BlocksWeaponDamage).\n'
  '    public enum MechAbilityKind { None, DamageAmp, Heal, Jump, Spin, Shield }'),
 ('            new MechPartDef { Id = "golem_legs", Name = "GOLEM LEGS",',
  '            // Set 1 Dome head (HEAD_Dome): an enemy drop (Enemy.rareDropPrefab).\n'
  '            new MechPartDef { Id = "dome_head", Name = "DOME HEAD", Kind = MechPartKind.Head, Health = 50f, AbilityCooldown = 20f,\n'
  '                              Ability = MechAbilityKind.Shield, AbilityDuration = 4f },\n'
  '            new MechPartDef { Id = "golem_legs", Name = "GOLEM LEGS",'),
])
patch('Player/MechWeaponEffects.cs', [
 ('                    && now < shieldUntil[(int)weapon.Socket]) return true;\n            return false;',
  '                    && now < shieldUntil[(int)weapon.Socket]) return true;\n'
  '            foreach (var ability in Abilities)   // the Dome head\'s Shield\n'
  '                if (ability != null && ability.Kind == MechAbilityKind.Shield && ability.IsActive(now)) return true;\n'
  '            return false;'),
])
patch('Player/MechPlayer.cs', [
 ('                if (ability.Kind == MechAbilityKind.Spin) PlaySound2D(damageAmpSound, damageAmpVolume);   // no sound of its own yet',
  '                if (ability.Kind == MechAbilityKind.Spin) PlaySound2D(damageAmpSound, damageAmpVolume);   // no sound of its own yet\n'
  '                if (ability.Kind == MechAbilityKind.Shield) PlaySound2D(damageAmpSound, damageAmpVolume); // no sound of its own yet'),
])
patch('Player/PartSwapWindow.cs', [
 ('                case MechAbilityKind.Spin:      return "Spin";', '                case MechAbilityKind.Spin:      return "Spin";\n                case MechAbilityKind.Shield:    return "Shield";'),
 ('                case MechAbilityKind.Spin:      return Num(def.AbilityDuration) + " s";', '                case MechAbilityKind.Spin:      return Num(def.AbilityDuration) + " s";\n                case MechAbilityKind.Shield:    return Num(def.AbilityDuration) + " s";'),
 ('                case "golem_head":  return hud.abilityIconHead;', '                case "golem_head":  return hud.abilityIconHead;\n                case "dome_head":   return hud.abilityIconHead;'),
])
patch('Player/MechHud.cs', [
 ('                case "golem_head":  return abilityIconHead;', '                case "golem_head":  return abilityIconHead;\n                case "dome_head":   return abilityIconHead;'),
])
patch('Enemy/Enemy.cs', [
 ('        public float dropChancePercent = 25f;',
  '        public float dropChancePercent = 25f;\n'
  '        // A second, rarer drop (the Dome head). Rolled first; when it drops, the usual part does not.\n'
  '        public Prefab rareDropPrefab;\n'
  '        public float rareDropChancePercent = 0f;'),
 ('            if (dropPrefab == null) return;\n            if (random.NextDouble() * 100.0 >= dropChancePercent) return;\n',
  '            Prefab dropping = dropPrefab;\n'
  '            if (rareDropPrefab != null && random.NextDouble() * 100.0 < rareDropChancePercent) dropping = rareDropPrefab;\n'
  '            else if (dropPrefab == null || random.NextDouble() * 100.0 >= dropChancePercent) return;\n'),
 ('            Entity drop = dropPrefab.Instantiate(position, rotation);', '            Entity drop = dropping.Instantiate(position, rotation);'),
])
install('MechAbilityVfx.cs')
