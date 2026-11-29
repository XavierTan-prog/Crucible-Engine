using System;
using System.Collections.Generic;
using System.Reflection;

namespace Crucible.Scripts
{
    // Run in the main menu: Run.ps1 -Probe TorsoSetsMenuProbe -Scene "Game/Main Menu Scene V2" -Label TorsoSets -TimeoutSeconds 90
    // Confirms each carousel slot with the real TorsoSelector and checks what it hands the game:
    //   set 1 (slot 1 Plain, slot 4 Moss): golem torso, the mech's own head and legs (specialist: golem head, fast legs)
    //   set 2 (slot 2 Ember): spinner torso, the mech's own head and legs
    //   set 3 (slot 3 Teal): spinner torso, shield head, big ball legs
    // then checks the loadout MechPlayer builds from each choice.
    public sealed class TorsoSetsMenuProbe : EntityScript
    {
        int failures, step;
        float age, mark;
        bool finished;
        TorsoSelector selector;
        static readonly FieldInfo selectedField = typeof(TorsoSelector).GetField("selected", BindingFlags.NonPublic | BindingFlags.Instance);
        static readonly FieldInfo slotsField = typeof(TorsoSelector).GetField("slots", BindingFlags.NonPublic | BindingFlags.Instance);
        static readonly MethodInfo startingPart = typeof(MechPlayer).GetMethod("StartingPart", BindingFlags.NonPublic | BindingFlags.Instance);

        void Check(bool ok, string text)
        {
            if (!ok) failures++;
            Log.Info("[SetsQA] " + (ok ? "PASS " : "FAIL ") + text);
        }

        void Finish()
        {
            finished = true;
            Log.Info("[SetsQA] END failures=" + failures);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), failures.ToString());
        }

        // The parts a mech with the default (specialist) start fields would start with, after this Confirm.
        static string Starts(MechSocket socket)
        {
            // MechPlayer.StartingPart on a fresh MechPlayer object reads only the statics and its start* defaults.
            var mech = (MechPlayer)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(MechPlayer));
            mech.startHead = "golem_head"; mech.startTorso = "golem_torso"; mech.startLegs = "fast_legs";
            return (string)startingPart.Invoke(mech, new object[] { socket });
        }

        void ConfirmSlot(int slot, string label, string torso, string head, string legs)
        {
            var slots = (List<Entity>)slotsField.GetValue(selector);
            if (slot >= slots.Count) { Check(false, label + ": slot " + (slot + 1) + " exists (" + slots.Count + " slots)"); return; }
            selectedField.SetValue(selector, slot);
            selector.Confirm();
            Check(TorsoSelector.HasChoice && TorsoSelector.ChosenPartId == torso
                  && TorsoSelector.ChosenHeadPartId == (head == "golem_head" ? "" : head)
                  && TorsoSelector.ChosenLegsPartId == (legs == "fast_legs" ? "" : legs),
                label + " (slot " + (slot + 1) + ", " + slots[slot].Name + "): menu stores " + TorsoSelector.ChosenPartId
                + " / head '" + TorsoSelector.ChosenHeadPartId + "' / legs '" + TorsoSelector.ChosenLegsPartId + "'");
            string t = Starts(MechSocket.Torso), h = Starts(MechSocket.Head), l = Starts(MechSocket.Legs);
            Check(t == torso && h == head && l == legs, label + ": the mech starts with " + t + ", " + h + ", " + l);
        }

        public override void OnUpdate(float dt)
        {
            if (finished) return;
            age += dt;
            if (age > 60f) { Check(false, "finished in time (step " + step + ")"); Finish(); return; }
            if (selector == null)
            {
                foreach (Entity e in new[] { Entity.Find("manager"), Entity.Find("Manager") })
                    if (e != null && e.GetComponent<TorsoSelector>() != null) selector = e.GetComponent<TorsoSelector>();
                return;
            }
            if (age < 3f) return;
            switch (step)
            {
                case 0:
                    selector.Open();
                    Check(selector.IsOpen, "torso carousel open");
                    var slots = (List<Entity>)slotsField.GetValue(selector);
                    Check(slots.Count == 4, "4 torsos in the carousel (" + slots.Count + ")");
                    mark = age; step++;
                    break;
                case 1:
                    if (age - mark < 1f) return;   // let the drop-in finish
                    ConfirmSlot(0, "Set 1 specialist", "golem_torso", "golem_head", "fast_legs");
                    ConfirmSlot(1, "Set 2 spinner torso only", "spinner_torso", "golem_head", "fast_legs");
                    ConfirmSlot(2, "Set 3 full spinner set", "spinner_torso", "shield_head", "big_ball_legs");
                    ConfirmSlot(1, "Set 2 again after set 3", "spinner_torso", "golem_head", "fast_legs");
                    ConfirmSlot(3, "Set 1 specialist (Moss colour)", "golem_torso", "golem_head", "fast_legs");
                    Finish();
                    break;
            }
        }
    }
}
