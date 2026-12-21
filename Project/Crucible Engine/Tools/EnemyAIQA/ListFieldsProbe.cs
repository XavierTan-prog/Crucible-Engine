using System;

namespace Crucible.Scripts
{
    // Run in the Zoo: Run.ps1 -Probe ListFieldsProbe -Label ListFields -TimeoutSeconds 90
    // Saved values for list (array) and [Serializable] struct fields reach the script: the probe's
    // own fields are filled from ListFieldsProbe.fields.json, and ListFieldsProbe.assets/List
    // Probe.asset (a ListProbeData) is loaded as a data asset. Covers numbers, strings, enums,
    // entity / prefab / data asset references, lists of [Serializable] classes and structs with
    // nested lists, Vector3 / Color fields, a single class field, and an array the save leaves out.
    public enum ProbeKind { Wait, Shoot, Rotate }

    [Serializable]
    public class ProbeStep
    {
        public string Label = "";
        public ProbeKind Kind;
        public float Value = 1f;
        public int[] Counts;
        public Vector3 Offset;
        public PartData Part;
    }

    [Serializable]
    public struct ProbePoint
    {
        public float X;
        public float Y;
    }

    public sealed class ListProbeData : ScriptableObject
    {
        public float[] Numbers;
        public ProbeStep[] Steps;
        public PartData[] Parts;
    }

    public sealed class ListFieldsProbe : EntityScript
    {
        public float[] Floats;
        public string[] Names;
        public ProbeKind[] Kinds;
        public Entity[] Targets;
        public Prefab[] Prefabs;
        public PartData[] Parts;
        public ProbeStep[] Steps;
        public ProbePoint[] Points;
        public Vector3 Offset;
        public Color Tint;
        public ProbeStep Single;
        public int[] Untouched = { 7, 8 };   // not in the saved fields: keeps its C# initializer

        int failures;
        float age;
        bool finished;

        void Check(bool ok, string text)
        {
            if (!ok) failures++;
            Log.Info("[ListQA] " + (ok ? "PASS " : "FAIL ") + text);
        }

        static string Show(float[] a) { return a == null ? "null" : "{" + string.Join(", ", Array.ConvertAll(a, x => x.ToString())) + "}"; }

        void CheckFields()
        {
            Check(Floats != null && Floats.Length == 3 && Floats[0] == 1.5f && Floats[1] == -2f && Floats[2] == 3f, "float[] " + Show(Floats));
            Check(Names != null && Names.Length == 3 && Names[0] == "a" && Names[1] == "" && Names[2] == "c", "string[] a, \"\", c");
            Check(Kinds != null && Kinds.Length == 2 && Kinds[0] == ProbeKind.Shoot && Kinds[1] == ProbeKind.Wait, "enum[] Shoot, Wait");
            Check(Targets != null && Targets.Length == 2 && Targets[0] == Entity && ReferenceEquals(Targets[1], null), "Entity[]: itself, then none");
            Check(Prefabs != null && Prefabs.Length == 1 && Prefabs[0] != null && Prefabs[0].Name == "Part Cannon", "Prefab[]: Part Cannon");
            Check(Parts != null && Parts.Length == 2 && ReferenceEquals(Parts[0], PartData.Find("cannon")) && ReferenceEquals(Parts[1], PartData.Find("sword")),
                  "PartData[]: the shared Cannon and Crystal Sword assets");

            bool steps = Steps != null && Steps.Length == 2;
            Check(steps, "ProbeStep[] has 2 items (" + (Steps == null ? "null" : Steps.Length.ToString()) + ")");
            if (steps)
            {
                ProbeStep a = Steps[0], b = Steps[1];
                Check(a != null && a.Label == "Fire" && a.Kind == ProbeKind.Shoot && a.Value == 3f, "step 0: Fire, Shoot, 3");
                Check(a != null && a.Counts != null && a.Counts.Length == 3 && a.Counts[2] == 3, "step 0: nested int[] {1, 2, 3}");
                Check(a != null && a.Offset.X == 1f && a.Offset.Y == 2f && a.Offset.Z == 3f, "step 0: Vector3 inside a struct (1, 2, 3)");
                Check(a != null && ReferenceEquals(a.Part, PartData.Find("cannon")), "step 0: data asset inside a struct");
                Check(b != null && b.Label == "Pause" && b.Kind == ProbeKind.Wait && b.Value == .5f, "step 1: Pause, Wait, 0.5");
                Check(b != null && b.Counts != null && b.Counts.Length == 0, "step 1: an empty nested list is an empty array");
            }
            Check(Points != null && Points.Length == 2 && Points[0].X == 1f && Points[0].Y == 2f && Points[1].X == 3f && Points[1].Y == 4f,
                  "struct[] (value types): (1, 2), (3, 4)");
            Check(Offset.X == 4f && Offset.Y == 5f && Offset.Z == 6f, "Vector3 field (4, 5, 6)");
            Check(Tint.R == 1f && Tint.G == 0f && Tint.B == 0f && Tint.A == 1f, "Color field red");
            Check(Single != null && Single.Label == "Solo" && Single.Value == 9f, "single [Serializable] class field: Solo, 9");
            Check(Untouched != null && Untouched.Length == 2 && Untouched[0] == 7, "an array not in the save keeps its initializer");
        }

        void CheckAsset()
        {
            ListProbeData data = ScriptableObject.Load<ListProbeData>("QA/List Probe.asset");
            Check(data != null, "List Probe.asset loads as a ListProbeData");
            if (data == null) return;
            Check(data.Numbers != null && data.Numbers.Length == 2 && data.Numbers[1] == 20f, "asset float[] {10, 20}");
            Check(data.Steps != null && data.Steps.Length == 1 && data.Steps[0].Kind == ProbeKind.Rotate && data.Steps[0].Value == 90f,
                  "asset ProbeStep[]: Rotate 90");
            Check(data.Parts != null && data.Parts.Length == 1 && ReferenceEquals(data.Parts[0], PartData.Find("sword")), "asset PartData[]: Crystal Sword");
        }

        public override void OnUpdate(float dt)
        {
            if (finished) return;
            age += dt;
            if (age < 1.5f) return;
            CheckFields();
            CheckAsset();
            finished = true;
            Log.Info("[ListQA] END failures=" + failures);
            string result = Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT");
            if (!string.IsNullOrEmpty(result)) System.IO.File.WriteAllText(result, failures.ToString());
        }
    }
}
