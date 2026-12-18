/*************************************************************************
* \file:         EnemyMoveNodes.cs
* \brief         Behaviour graph nodes and arrow conditions for an enemy's
*                Moves (EnemyData): the graph decides WHEN, the data asset
*                says WHAT each move is.
*
* \details
*    The enemy's EnemyData lists its moves (what each is, its reach, its
*    cooldown). Its Behaviour - a state graph, set on the Moves tab - uses
*    them with these nodes:
*
*        Use Any Move   the usual attack: any of its moves usable right now,
*                       all equally likely (walks into range first)
*        Use Move       one move by name, from a dropdown of the moves of the
*                       enemies that use this graph
*        Pick Move      one of its Use Move children, by their Weights, among
*                       those usable right now (a boss's move set per state)
*
*    and switches states with these conditions on its arrows:
*
*        Move Ready, Health Below, In Phase, Reloading, Magazine Below
*
*    Use Any Move is the old pair Request Weapon Attack + Wait For Weapon
*    Attack in one node (same rules), so the standard graphs behave as they
*    did ("Telegraphed Weapon Attack.behaviorgraph" uses it).
*
*    The graph owns every decision: how often (Weight), whether it may start
*    while still walking in (While Moving), and which moves each phase uses
*    (In Phase arrows to states with their own moves). The move keeps what it
*    IS: its attack, reach, facing, cooldown and timing.
*
**************************************************************************/
using System;
using System.Collections.Generic;
using Crucible;
using Crucible.AI;

namespace Crucible.Scripts
{
    /// <summary>
    /// What the dropdowns of these nodes offer (ChoicesAttribute): the moves and phases of the
    /// enemies whose EnemyData Behaviour is the graph being edited - or, when none is (an unsaved
    /// graph, a shared subgraph), of every enemy.
    /// </summary>
    public static class EnemyGraphChoices
    {
        static List<EnemyData> UsersOf(ulong graphId)
        {
            var all = new List<EnemyData>(ScriptableObject.LoadAll<EnemyData>());
            var users = new List<EnemyData>();
            foreach (EnemyData data in all)
                if (data != null && data.Behaviour != null && graphId != 0 && data.Behaviour.Id == graphId) users.Add(data);
            return users.Count > 0 ? users : all;
        }

        static void AddMoves(EnemyMove[] moves, List<string> names)
        {
            if (moves == null) return;
            foreach (EnemyMove move in moves)
                if (move != null && !string.IsNullOrEmpty(move.Name) && !names.Contains(move.Name)) names.Add(move.Name);
        }

        public static string[] Moves(ulong graphId)
        {
            var names = new List<string>();
            foreach (EnemyData data in UsersOf(graphId)) AddMoves(data.Moves, names);
            return names.ToArray();
        }

        public const string FirstPhase = "First";

        public static string[] Phases(ulong graphId)
        {
            var names = new List<string> { FirstPhase };
            foreach (EnemyData data in UsersOf(graphId))
                if (data.Phases != null)
                    foreach (EnemyPhase phase in data.Phases)
                        if (phase != null && !string.IsNullOrEmpty(phase.Name) && !names.Contains(phase.Name)) names.Add(phase.Name);
            return names.ToArray();
        }
    }

    // ---------------------------------------------------------------------------------------- nodes

    /// <summary>Shared by Use Move and Use Any Move: get the attack going, then hold for it to play out.</summary>
    public abstract class EnemyMoveAction : EnemyGraphAction
    {
        public static string[] MoveNames(ulong graphId) { return EnemyGraphChoices.Moves(graphId); }

        bool started, adopted;

        protected override void Begin() { started = adopted; adopted = false; BeginMove(); }

        /// <summary>Pick Move already started this node's move: its next run only holds for it.</summary>
        internal void AdoptStartedAttack() { adopted = true; }

        protected virtual void BeginMove() {}

        /// <summary>Before the attack starts, each frame: Running to keep trying, Success once started, Failure to give up.</summary>
        protected abstract Status TryStart();

        protected override Status Tick()
        {
            if (!started)
            {
                Status status = TryStart();
                if (status != Status.Success) return status;
                started = true;
            }
            // Wait For Weapon Attack: hold (keeping the swing's facing) until it has played out.
            Controller.HoldForAttack();
            if (!Controller.SensePlayer()) { Controller.CancelAttack(); return Status.Failure; }
            return Controller.AttackInProgress ? Status.Running : Status.Success;
        }

        // Cut short (the state ended, the tree was aborted): the hit must not land later.
        protected override void OnEnd() { if (started && Controller != null) Controller.CancelAttack(); }
    }

    [NodeDescription(name: "Use Any Move", story: "Use any move", category: "Lithomachia/Enemy", id: "enemy_use_any_move",
                     description: "Its usual attack: walks into range, waits until one of its moves can be used (range, facing, cooldown, its weapon's pace), picks one by Weight, and succeeds once it has played out. Fails if it loses the player.")]
    public sealed class UseAnyMoveAction : EnemyMoveAction
    {
        public bool WhileMoving;          // start one as soon as it can, even while still walking into position

        // Request Weapon Attack's rules, unchanged (While Moving off).
        protected override Status TryStart()
        {
            if (!Controller.SensePlayer()) { Controller.Hold("Lost player"); return Status.Failure; }
            bool inPlace = Controller.Approach();
            if ((!inPlace && !WhileMoving) || Controller.CooldownRemaining > 0f) return Status.Running;
            return Controller.RequestAttack() ? Status.Success : Status.Running;
        }
    }

    [NodeDescription(name: "Use Move", story: "Use [Move]", category: "Lithomachia/Enemy", id: "enemy_use_move",
                     description: "Uses one of its moves by name: walks into range the way it always does, waits until that move can be used, then succeeds once it has played out. Fails if it loses the player, has no move by that name (in this phase), or - with If Ready Only - the move isn't ready right now.")]
    public sealed class UseMoveAction : EnemyMoveAction
    {
        [Choices(nameof(MoveNames))] public string Move = "";
        public float Weight = 1f;         // under a Pick Move: how often it is picked against the others (2 = twice as often as 1)
        public bool WhileMoving;          // start it as soon as it can, even while still walking into position (a poke while closing in)
        public bool IfReadyOnly;          // fail straight away if it is on cooldown (a Try In Order then tries the next)
        public float GiveUpAfter;         // seconds; fail if it still couldn't start it by then (0 = keep trying)

        /// <summary>Its move among the enemy's (-1 = none), for Pick Move.</summary>
        internal int MoveIndexOn(Enemy enemy) { return enemy != null ? enemy.MoveIndex(Move) : -1; }

        int index;
        float waited;
        static readonly Dictionary<string, bool> warned = new Dictionary<string, bool>();

        protected override void BeginMove()
        {
            waited = 0f;
            index = Controller.MoveIndex(Move);
            if (index >= 0 || warned.ContainsKey(Move ?? "")) return;
            warned[Move ?? ""] = true;   // once per name, not per enemy
            Log.Warning("[AI] Use Move: " + Controller.Entity.Name + " has no move called '" + Move + "' (now) - the node fails");
        }

        protected override Status TryStart()
        {
            if (index < 0) return Status.Failure;
            if (!Controller.SensePlayer()) { Controller.Hold("Lost player"); return Status.Failure; }
            if (IfReadyOnly && Controller.MoveReadyIn(index) > 0f) return Status.Failure;
            waited += DeltaTime;
            if (GiveUpAfter > 0f && waited > GiveUpAfter) return Status.Failure;
            bool inPlace = Controller.Approach();
            if (!inPlace && !WhileMoving) return Status.Running;
            return Controller.RequestMove(index) ? Status.Success : Status.Running;
        }
    }

    [NodeDescription(name: "Pick Move", story: "Pick a move", category: "Lithomachia/Enemy", id: "enemy_pick_move",
                     description: "Its children are Use Move nodes: walks into range, waits until one of their moves can be used, picks one of those by the children's Weights and plays it (that child holds for it). Succeeds once it has played out; fails if it loses the player or none of the moves exist.")]
    public sealed class PickMoveComposite : Composite
    {
        Enemy enemy;
        Node playing;
        readonly List<int> among = new List<int>();
        readonly List<float> weights = new List<float>();
        readonly List<UseMoveAction> owners = new List<UseMoveAction>();
        static readonly Dictionary<string, bool> warned = new Dictionary<string, bool>();

        protected override Status OnStart()
        {
            playing = null;
            if (enemy == null && Self != null) enemy = Self.GetComponent<Enemy>();
            return enemy != null && enemy.IsReady && Children.Count > 0 ? Status.Running : Status.Failure;
        }

        protected override Status OnUpdate()
        {
            if (enemy == null || !enemy.IsReady) return Status.Failure;
            if (playing != null) return playing.Tick(DeltaTime);   // its child holds for the move
            if (DeltaTime <= 0f || enemy.IsFrozen) return Status.Running;
            if (!enemy.SensePlayer()) { enemy.Hold("Lost player"); return Status.Failure; }

            // Its children's moves: those it may start from here (in place, or While Moving).
            bool inPlace = enemy.Approach();
            among.Clear(); weights.Clear(); owners.Clear();
            bool any = false;
            foreach (Node child in Children)
            {
                var use = child as UseMoveAction;
                if (use == null) { WarnOnce("a Pick Move child that isn't a Use Move is ignored"); continue; }
                int index = use.MoveIndexOn(enemy);
                if (index < 0) continue;
                any = true;
                if (!inPlace && !use.WhileMoving) continue;
                among.Add(index); weights.Add(Math.Max(0f, use.Weight)); owners.Add(use);
            }
            if (!any) { WarnOnce(enemy.Entity.Name + " has none of its children's moves (now)"); return Status.Failure; }
            if (among.Count == 0 || !enemy.RequestMoves(among, weights)) return Status.Running;

            // The child whose move started takes over: it holds for the attack to play out.
            EnemyMove started = enemy.CurrentMove;
            for (int i = 0; i < among.Count && playing == null; i++)
                if (enemy.moves[among[i]] == started) playing = owners[i];
            if (playing == null) return Status.Running;   // a phase's opening started instead: try again after it
            ((UseMoveAction)playing).AdoptStartedAttack();
            return playing.Tick(DeltaTime);
        }

        protected override void OnEnd() { playing = null; }

        static void WarnOnce(string what)
        {
            if (warned.ContainsKey(what)) return;
            warned[what] = true;
            Log.Warning("[AI] Pick Move: " + what);
        }
    }

    // ----------------------------------------------------------------------------------- conditions

    /// <summary>Base of the enemy arrow conditions: its Enemy, found once.</summary>
    public abstract class EnemyCondition : Condition
    {
        public static string[] MoveNames(ulong graphId) { return EnemyGraphChoices.Moves(graphId); }
        public static string[] PhaseNames(ulong graphId) { return EnemyGraphChoices.Phases(graphId); }

        Enemy enemy;
        protected Enemy Controller
        {
            get
            {
                if (enemy == null && Self != null) enemy = Self.GetComponent<Enemy>();
                return enemy != null && enemy.IsReady ? enemy : null;
            }
        }
    }

    [NodeDescription(name: "Move Ready", story: "[Move] is ready", category: "Conditions/Enemy", id: "enemy_move_ready",
                     description: "Passes when that move is off its cooldown and its weapon is ready (fire rate, reload). In Reach: and it could hit the target from where it stands.")]
    public sealed class MoveReadyCondition : EnemyCondition
    {
        [Choices(nameof(MoveNames))] public string Move = "";
        public bool InReach;

        public override bool IsTrue()
        {
            Enemy e = Controller;
            int index = e != null ? e.MoveIndex(Move) : -1;
            return index >= 0 && e.MoveReadyIn(index) <= 0f && (!InReach || e.MoveInReach(index));
        }
    }

    [NodeDescription(name: "Health Below", story: "Health below [Percent] %", category: "Conditions/Enemy", id: "enemy_health_below",
                     description: "Passes when its health is below this % of its maximum.")]
    public sealed class HealthBelowCondition : EnemyCondition
    {
        public float Percent = 50f;

        public override bool IsTrue()
        {
            Enemy e = Controller;
            return e != null && e.MaximumHealth > 0f && e.CurrentHealth / e.MaximumHealth * 100f < Percent;
        }
    }

    [NodeDescription(name: "In Phase", story: "In phase [Phase]", category: "Conditions/Enemy", id: "enemy_in_phase",
                     description: "Passes while it is in that phase (EnemyData Phases, by name; First = before any of them).")]
    public sealed class InPhaseCondition : EnemyCondition
    {
        [Choices(nameof(PhaseNames))] public string Phase = EnemyGraphChoices.FirstPhase;

        public override bool IsTrue()
        {
            Enemy e = Controller;
            if (e == null) return false;
            if (string.IsNullOrEmpty(Phase) || string.Equals(Phase, EnemyGraphChoices.FirstPhase, StringComparison.OrdinalIgnoreCase))
                return e.CurrentPhase == 0;
            return e.CurrentPhase > 0 && string.Equals(e.CurrentPhaseName, Phase, StringComparison.OrdinalIgnoreCase);
        }
    }

    [NodeDescription(name: "Reloading", story: "Reloading", category: "Conditions/Enemy", id: "enemy_reloading",
                     description: "Passes while its weapon is reloading.")]
    public sealed class ReloadingCondition : EnemyCondition
    {
        public override bool IsTrue() { Enemy e = Controller; return e != null && e.Reloading; }
    }

    [NodeDescription(name: "Magazine Below", story: "Magazine below [Percent] %", category: "Conditions/Enemy", id: "enemy_magazine_below",
                     description: "Passes when fewer than this % of its weapon's magazine is left (a weapon with no magazine is always full).")]
    public sealed class MagazineBelowCondition : EnemyCondition
    {
        public float Percent = 50f;

        public override bool IsTrue() { Enemy e = Controller; return e != null && e.MagazineFraction * 100f < Percent; }
    }
}
