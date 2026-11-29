"""Second round: effects hooks (muzzle flashes, ability VFX, Spin ring), enemy telegraph outline, enemy sword attack types."""
import sys, os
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
    if not os.path.exists(dst) or open(dst, encoding='utf-8', newline='').read() != new:
        open(dst, 'w', encoding='utf-8', newline='').write(new); print('wrote Player/' + name)
    else: print('unchanged Player/' + name)

patch('Player/MechPart.cs', [
 ('        public Prefab projectile;\n',
  '        public Prefab projectile;\n'
  '        // A one-burst particle prefab (Assets/Prefabs/VFX/*_FireVFX) spawned at the Muzzle on every accepted attack.\n'
  '        public Prefab fireVfx;\n'
  '        public float fireVfxSeconds = 3f;   // removed after this long\n'),
 ('            SetIdle(false);   // MechWeaponAnimator.PlayAttack resets the weapon idle\n',
  '            SetIdle(false);   // MechWeaponAnimator.PlayAttack resets the weapon idle\n'
  '            if (fireVfx != null)\n'
  '            {\n'
  '                Entity muzzle = Entity.FindChild("Muzzle");\n'
  '                Transform at = muzzle != null ? muzzle.Transform : Transform;\n'
  '                Entity flash = fireVfx.Instantiate(at.WorldPosition, at.WorldRotation);\n'
  '                if (flash != null) Entity.Destroy(flash, Math.Max(0.1f, fireVfxSeconds));\n'
  '            }\n'),
])
patch('Player/MechBodyAnimation.cs', [
 ('        void InstallTorsoRig()\n        {\n', '        void InstallTorsoRig()\n        {\n            HookAbilityVfx();   // MechAbilityVfx.cs\n'),
 ('            UpdateSpin(now);\n        }', '            UpdateSpin(now);\n            UpdateSpinRing();   // MechAbilityVfx.cs\n        }'),
 ('        public float spinMeleeReachGolems = 1.5f;', '        public float spinMeleeReachGolems = 1f;  '),
])
patch('Enemy/EnemyAnimation.cs', [
 ('        public string attackAnimation = "Slash";   // "Slash", "Cannon" or "None" - see above\n',
  '        public string attackAnimation = "Slash";   // "Slash", "Cannon" or "None" - see above\n'
  '        // "Slash" only, with AC_ENEMY_Fodder: which melee clip each attack plays, in turn. Empty = the claw slash\n'
  '        // (0). "1,2" alternates the sword slashes left / right; 3 is the overhead sword slam.\n'
  '        public string attackTypes = "";\n'
  '        int attackTypeIndex;\n\n'
  '        int NextAttackType()\n'
  '        {\n'
  '            if (string.IsNullOrEmpty(attackTypes)) return 0;\n'
  '            string[] types = attackTypes.Split(\',\');\n'
  '            int type;\n'
  '            return int.TryParse(types[attackTypeIndex++ % types.Length].Trim(), out type) ? type : 0;\n'
  '        }\n'),
 ('            if (attackAnimation == "Slash") Trigger("Attack");\n            else if (attackAnimation == "Cannon") Trigger("Charge");',
  '            if (attackAnimation == "Slash") { SetInteger("AttackType", NextAttackType()); Trigger("Attack"); }\n            else if (attackAnimation == "Cannon") Trigger("Charge");'),
 ('        void AnimateAttackRelease()\n        {\n', '        void AnimateAttackRelease()\n        {\n            if (!melee) SpawnFireVfx();   // EnemyWeapon.cs\n'),
])
patch('Enemy/EnemyWeapon.cs', [
 ('        public Prefab boltPrefab;',
  '        public float telegraphOutlineWidth = 0.1f;   // metres: the outline of the whole strike lane, there from the first frame\n'
  '        public Prefab fireVfx;                       // a one-burst particle prefab spawned at "Weapon Muzzle" when a shot leaves\n'
  '        readonly Entity[] telegraphEdges = new Entity[4];\n'
  '        public Prefab boltPrefab;'),
 ('            telegraphEntity = Entity.FindChild("Telegraph");\n',
  '            telegraphEntity = Entity.FindChild("Telegraph");\n'
  '            // Optional: "Telegraph Edge 1..4", flat boxes like the Telegraph, drawn as its outline.\n'
  '            for (int i = 0; i < telegraphEdges.Length; i++)\n'
  '            {\n'
  '                Entity edge = Entity.FindChild("Telegraph Edge " + (i + 1));\n'
  '                telegraphEdges[i] = edge != null && edge.HasComponent<MeshRenderer>() ? edge : null;\n'
  '            }\n'),
 ('            if (renderer.Visible != show) renderer.Visible = show;\n            UpdateSplashTelegraph(show);\n',
  '            if (renderer.Visible != show) renderer.Visible = show;\n            ShowTelegraphEdges(show);\n            UpdateSplashTelegraph(show);\n'),
 ('                telegraphThickness, filled / Math.Max(.001f, Math.Abs(scale.Z)));\n        }\n',
  '                telegraphThickness, filled / Math.Max(.001f, Math.Abs(scale.Z)));\n'
  '            PlaceTelegraphEdges(start, direction, length, width, scale);\n'
  '        }\n\n'
  '        // The outline: four thin bars round the WHOLE lane (near, far, left, right), there from the first\n'
  '        // frame of the wind-up, so the area is readable at once; the box above fills it as the hit comes\n'
  '        // and the hit lands as it reaches the far bar.\n'
  '        void PlaceTelegraphEdges(Vector3 start, Vector3 direction, float length, float width, Vector3 rootScale)\n'
  '        {\n'
  '            if (telegraphEdges[0] == null && telegraphEdges[1] == null && telegraphEdges[2] == null && telegraphEdges[3] == null) return;\n'
  '            float line = Math.Max(0.02f, telegraphOutlineWidth);\n'
  '            float sx = Math.Max(.001f, Math.Abs(rootScale.X)), sz = Math.Max(.001f, Math.Abs(rootScale.Z));\n'
  '            Vector3 side = Vector3.Cross(direction, Vector3.Up).Normalized;\n'
  '            Quaternion facing = Quaternion.LookRotation(direction);\n'
  '            Vector3 lift = Vector3.Up * 0.01f;   // just above the fill, so the two never flicker\n'
  '            Vector3 middle = start + direction * (length * 0.5f) + lift;\n'
  '            PlaceTelegraphEdge(telegraphEdges[0], start + lift, facing, width + line, line, sx, sz);\n'
  '            PlaceTelegraphEdge(telegraphEdges[1], start + direction * length + lift, facing, width + line, line, sx, sz);\n'
  '            PlaceTelegraphEdge(telegraphEdges[2], middle - side * (width * 0.5f), facing, line, length, sx, sz);\n'
  '            PlaceTelegraphEdge(telegraphEdges[3], middle + side * (width * 0.5f), facing, line, length, sx, sz);\n'
  '        }\n\n'
  '        void PlaceTelegraphEdge(Entity edge, Vector3 position, Quaternion rotation, float width, float depth, float sx, float sz)\n'
  '        {\n'
  '            if (edge == null) return;\n'
  '            edge.Transform.WorldPosition = position;\n'
  '            edge.Transform.WorldRotation = rotation;\n'
  '            edge.Transform.Scale = new Vector3(width / sx, telegraphThickness, depth / sz);\n'
  '        }\n\n'
  '        void ShowTelegraphEdges(bool show)\n'
  '        {\n'
  '            foreach (Entity edge in telegraphEdges)\n'
  '                if (edge != null && edge.MeshRenderer.Visible != show) edge.MeshRenderer.Visible = show;\n'
  '        }\n\n'
  '        // A shot leaves: the muzzle flash, where the weapon\'s muzzle is.\n'
  '        void SpawnFireVfx()\n'
  '        {\n'
  '            if (fireVfx == null) return;\n'
  '            Entity at = Entity.FindChild("Weapon Muzzle") ?? Entity.FindChild("Weapon Model") ?? Entity;\n'
  '            Entity flash = fireVfx.Instantiate(at.Transform.WorldPosition, at.Transform.WorldRotation);\n'
  '            if (flash != null) Entity.Destroy(flash, 3f);\n'
  '        }\n'),
 ('            if (telegraphEntity != null && telegraphEntity.MeshRenderer.Visible) telegraphEntity.MeshRenderer.Visible = false;\n',
  '            if (telegraphEntity != null && telegraphEntity.MeshRenderer.Visible) telegraphEntity.MeshRenderer.Visible = false;\n            ShowTelegraphEdges(false);\n'),
])
install('MechBodyAnimation.cs') if False else None
install('MechAbilityVfx.cs')
