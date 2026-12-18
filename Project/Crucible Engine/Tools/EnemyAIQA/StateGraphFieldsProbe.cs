using System;
using System.Collections.Generic;
using Crucible;
using Crucible.AI;

namespace Crucible.Scripts
{
    /// <summary>A data asset with a StateGraph field (StateGraphFieldsProbe.assets/Graph Holder.asset: the Crossbow graph).</summary>
    public sealed class QAGraphHolder : ScriptableObject
    {
        public StateGraph Behaviour;
    }

    /// <summary>A node with a [Choices] field, for NodeHost.Choices.</summary>
    [NodeDescription(name: "QA Choices", category: "QA", id: "qa_choices_probe")]
    public sealed class QAChoicesNode : Crucible.AI.Action
    {
        [Choices(nameof(Picks))] public string Pick = "";
        [Choices("NoSuchMethod")] public string Broken = "";
        public string Plain = "";

        public static string[] Picks(ulong graphId) { return new[] { "Swing", "", "Shoot", "graph " + graphId }; }

        protected override Status OnUpdate() { return Status.Success; }
    }

    // Run: Run.ps1 -Probe StateGraphFieldsProbe -Label StateGraphFields -TimeoutSeconds 180
    // The engine side of graph-driven enemies (Stage 2): a StateGraph field in a script and in a data
    // asset, StateGraphAgent.Graph read and swapped during Play, and a [Choices] node field's list.
    public sealed class StateGraphFieldsProbe : EntityScript
    {
        public StateGraph Graph;   // StateGraphFieldsProbe.fields.json: the Mace graph

        const ulong MaceGraph = 4968574966415897207UL, CrossbowGraph = 8368320002347871704UL;
        IEnumerator<float> steps;
        float wait;
        int pass, fail;

        public override void OnCreate() { steps = Run(); }

        public override void OnUpdate(float dt)
        {
            if (steps == null || (wait -= dt) > 0f) return;
            try { if (steps.MoveNext()) { wait = steps.Current; return; } }
            catch (Exception ex) { Check(false, ex.ToString()); }
            steps = null;
            Log.Info("[GraphQA] " + pass + " passed; END failures=" + fail);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), fail.ToString());
        }

        void Check(bool ok, string msg)
        {
            if (ok) pass++; else fail++;
            Log.Info("[GraphQA] " + (ok ? "PASS " : "FAIL ") + msg);
        }

        IEnumerator<float> Run()
        {
            yield return 1.0f;

            // ---- Fields
            Check(Graph != null && Graph.Id == MaceGraph && Graph.Name == "Golem Mace.stategraph",
                  "a script's StateGraph field loads its saved file (" + (Graph != null ? Graph.Name : "null") + ")");
            QAGraphHolder holder = ScriptableObject.Load<QAGraphHolder>("QA/Graph Holder.asset");
            Check(holder != null && holder.Behaviour != null && holder.Behaviour.Id == CrossbowGraph,
                  "a data asset's StateGraph field loads (" + (holder != null && holder.Behaviour != null ? holder.Behaviour.Name : "null") + ")");
            Check(StateGraph.FromAssetId(MaceGraph) == Graph && StateGraph.FromAssetId(0) == null, "StateGraph.FromAssetId and ==");

            // ---- StateGraphAgent.Graph
            Prefab fodder = Entity.Find("Combat Test - Sword Fodder").GetComponent<ZooCombatSpawnPad>().enemyPrefab;
            Entity actor = fodder.Instantiate(new Vector3(-55f, 1.6f, -46f), Quaternion.Identity);
            yield return 0.3f;
            StateGraphAgent brain = actor.GetComponent<StateGraphAgent>();
            Check(brain != null && brain.Graph != null && brain.Graph.Id == MaceGraph,
                  "Graph reads the prefab's graph (" + (brain != null && brain.Graph != null ? brain.Graph.Name : "null") + ")");
            yield return 0.3f;
            string before = brain.CurrentState;
            brain.Graph = holder.Behaviour;
            yield return 0.3f;
            Check(brain.Graph == holder.Behaviour && brain.CurrentState == "Small Type 3 - Crossbow",
                  "setting Graph during Play swaps the brain (" + before + " -> " + brain.CurrentState + ")");
            brain.Graph = StateGraph.FromAssetId(12345);   // not a .stategraph: refused
            yield return 0.1f;
            Check(brain.Graph == holder.Behaviour, "a file that isn't a .stategraph is refused (still " + brain.Graph + ")");
            brain.Graph = null;
            yield return 0.3f;
            Check(brain.Graph == null && brain.CurrentState == "", "Graph = null: no brain (state '" + brain.CurrentState + "')");
            brain.Graph = Graph;
            yield return 0.3f;
            Check(brain.CurrentState == "Small Type 1 - Overhead", "and back to the Mace graph (" + brain.CurrentState + ")");
            Destroy(actor);

            // ---- [Choices]
            string catalog = NodeHost.Catalog();
            int at = catalog.IndexOf("\"qa_choices_probe\"", StringComparison.Ordinal);
            string entry = at >= 0 ? catalog.Substring(at, Math.Min(900, catalog.Length - at)) : "";
            Check(entry.Contains("\"name\":\"pick\"") && entry.IndexOf("\"choices\":true", StringComparison.Ordinal) > 0
                  && entry.IndexOf("\"plain\"", StringComparison.Ordinal) > 0
                  && entry.Substring(entry.IndexOf("\"plain\"", StringComparison.Ordinal)).IndexOf("\"choices\"", StringComparison.Ordinal) < 0,
                  "the catalog marks [Choices] fields, and only those");
            string picks = NodeHost.Choices("qa_choices_probe", "Pick", "77");
            Check(picks == "Swing\nShoot\ngraph 77", "Choices lists the method's values for the graph, blanks dropped (" + picks.Replace("\n", " | ") + ")");
            Check(NodeHost.Choices("qa_choices_probe", "Broken", "77") == "" && NodeHost.Choices("qa_choices_probe", "Plain", "77") == ""
                  && NodeHost.Choices("no_such_node", "Pick", "77") == "", "no list for a missing method, a plain field or an unknown node");
            yield return 0f;
        }
    }
}
